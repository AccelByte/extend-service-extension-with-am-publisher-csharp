// Copyright (c) 2022-2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using Grpc.Core;
using Grpc.Core.Interceptors;
using Google.Protobuf.Reflection;

using AccelByte.Sdk.Core;
using AccelByte.Sdk.Feature.LocalTokenValidation;
using Grpc.Gateway.ProtocGenOpenapiv2.Options;
using Microsoft.Extensions.Primitives;

using AccelByte.Extend.ServiceExtension.Server.Observability;

namespace AccelByte.Extend.ServiceExtension.Server
{
    public class AuthorizationInterceptor : Interceptor
    {
        private static readonly Regex NamespacePlaceholderRegex = 
            new Regex(@"\{(namespace|NAMESPACE)\}", RegexOptions.Compiled);        

        private readonly ILogger<AuthorizationInterceptor> _Logger;

        private readonly IAccelByteServiceProvider _ABProvider;

        private readonly string _Namespace;

        public AuthorizationInterceptor(ILogger<AuthorizationInterceptor> logger, IAccelByteServiceProvider abSdkProvider)
        {
            _Logger = logger;
            _ABProvider = abSdkProvider;
            _Namespace = abSdkProvider.Config.Namespace;
        }

        private bool IsInternalMethod(string method)
        {
            // CRITICAL: Dynamically whitelist gRPC internal methods (reflection, health checks)
            // 
            // WHY:
            // These methods are NOT defined in our proto files, so FindMethodDescriptor() returns null.
            // Without this check, the code would skip to "authentication is required" and REJECT these calls.
            // This would break:
            //   - Health checks (Kubernetes liveness/readiness probes)
            //   - gRPC reflection (service discovery, grpcurl, etc.)
            //
            // DO NOT REMOVE unless you want infrastructure failures!
            return method.StartsWith("/grpc.reflection.") || 
                   method.StartsWith("/grpc.health.");
        }

        private void ValidateToken(string token, string permission, int action)
        {
            bool isValid;
            try
            {
                if (!string.IsNullOrEmpty(permission) && action > 0) { isValid = _ABProvider.Sdk.ValidateToken(token, permission, action); }
                else { isValid = _ABProvider.Sdk.ValidateToken(token); }
            }
            catch (Exception ex)
            {
                _Logger.LogWarning(ex, "Failed to validate token{WithPermissions}", 
                    !string.IsNullOrEmpty(permission) && action > 0 ? " with permissions" : "");
                throw new RpcException(new Status(StatusCode.PermissionDenied, "Access denied"));
            }

            if (!isValid) throw new RpcException(new Status(StatusCode.PermissionDenied, "Access denied"));
        }

        private void Authenticate(ServerCallContext context)
        {
            // Skip authentication for internal gRPC methods (health, reflection)
            if (IsInternalMethod(context.Method)) return;

            string methodName = context.Method.Replace('/', '.').Substring(1);
            MethodDescriptor? methodDesc = null;
            foreach (var mdItem in Service.Descriptor.Methods)
            {
                if (mdItem.FullName == methodName)
                {
                    methodDesc = mdItem;
                    break;
                }
            }

            if (methodDesc == null)
                throw new RpcException(new Status(StatusCode.NotFound, "Suitable method not found."));

            bool requiresToken = false;
            string permission = "";
            int action = 0;

            if (methodDesc != null)
            {
                MethodOptions mOpts = methodDesc.GetOptions();

                if (mOpts.HasExtension(PermissionExtensions.Resource))
                    permission = mOpts.GetExtension(PermissionExtensions.Resource);

                if (mOpts.HasExtension(PermissionExtensions.Action))
                    action = (int)mOpts.GetExtension(PermissionExtensions.Action);

                if (mOpts.HasExtension(AnnotationsExtensions.Openapiv2Operation))
                {
                    var openApiOps = mOpts.GetExtension(AnnotationsExtensions.Openapiv2Operation);
                    if (openApiOps != null && openApiOps.Security.Count > 0)
                    {
                        SecurityRequirement secReq = openApiOps.Security[0];
                        requiresToken = secReq.SecurityRequirement_.ContainsKey("Bearer");
                    }
                }

                if (!requiresToken && string.IsNullOrEmpty(permission) && action == 0) return;
            }

            string? authToken = context.RequestHeaders.GetValue("authorization");
            if (authToken == null) throw new RpcException(new Status(StatusCode.Unauthenticated, "Authorization required"));

            string[] authParts = authToken.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (authParts.Length != 2 || authParts[0] != "Bearer")
                throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid authorization header format"));

            string token = authParts[1];
            if (string.IsNullOrEmpty(token)) throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid authorization header format"));

            AccessTokenPayload? payload;
            try { payload = _ABProvider.Sdk.ParseAccessToken(token, false); }
            catch (Exception ex)
            {
                _Logger.LogWarning(ex, "Failed to parse access token");
                throw new RpcException(new Status(StatusCode.Unauthenticated, "Invalid access token"));
            }

            if (payload == null) throw new RpcException(new Status(StatusCode.Unauthenticated, "Invalid access token"));

            if (!string.IsNullOrEmpty(payload.ExtendNamespace) && payload.ExtendNamespace != _Namespace)
                throw new RpcException(new Status(StatusCode.PermissionDenied, "Access denied"));

            permission = NamespacePlaceholderRegex.Replace(permission, (m) => _ABProvider.Sdk.Namespace);
            ValidateToken(token, permission, action);
        }

        private void HandleAuthentication(ServerCallContext context)
        {
            try { Authenticate(context); }
            catch (RpcException) { throw; }
            catch (ArgumentException ex)
            {
                _Logger.LogWarning(ex, "Invalid argument during authentication");
                throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid request"));
            }
            catch (UnauthorizedAccessException ex)
            {
                _Logger.LogWarning(ex, "Unauthorized access attempt");
                throw new RpcException(new Status(StatusCode.Unauthenticated, "Authorization required"));
            }
            catch (Exception ex)
            {
                // A fault in the token check itself, not a bad token: marked on the SERVER span and
                // logged once, so the reason for the 500 is visible in the trace and the logs.
                Obs.RecordError(_Logger, ex, "unexpected error during authentication");
                throw new RpcException(new Status(StatusCode.Internal, "Internal server error"));
            }
        }

        public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
            TRequest request, 
            ServerCallContext context, 
            UnaryServerMethod<TRequest, TResponse> continuation)
        {
            HandleAuthentication(context);
            return await continuation(request, context);
        }

        public override async Task ServerStreamingServerHandler<TRequest, TResponse>(
            TRequest request, 
            IServerStreamWriter<TResponse> responseStream, 
            ServerCallContext context, 
            ServerStreamingServerMethod<TRequest, TResponse> continuation)
        {
            HandleAuthentication(context);
            await continuation(request, responseStream, context);
        }

        public override async Task<TResponse> ClientStreamingServerHandler<TRequest, TResponse>(
            IAsyncStreamReader<TRequest> requestStream, 
            ServerCallContext context, 
            ClientStreamingServerMethod<TRequest, TResponse> continuation)
        {
            HandleAuthentication(context);
            return await continuation(requestStream, context);
        }

        public override async Task DuplexStreamingServerHandler<TRequest, TResponse>(
            IAsyncStreamReader<TRequest> requestStream, 
            IServerStreamWriter<TResponse> responseStream, 
            ServerCallContext context, 
            DuplexStreamingServerMethod<TRequest, TResponse> continuation)
        {
            HandleAuthentication(context);
            await continuation(requestStream, responseStream, context);
        }
    }
}

