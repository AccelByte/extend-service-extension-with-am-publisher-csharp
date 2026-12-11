// Copyright (c) 2022-2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Grpc.Core;
using Grpc.Core.Interceptors;

using AccelByte.Extend.ServiceExtension.Server.Observability;

namespace AccelByte.Extend.ServiceExtension.Server
{
    public class ExceptionHandlingInterceptor : Interceptor
    {
        private readonly ILogger<ExceptionHandlingInterceptor> _Logger;

        public ExceptionHandlingInterceptor(ILogger<ExceptionHandlingInterceptor> logger)
        {
            _Logger = logger;
        }

        public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
        {
            try
            {
                return await continuation(request, context);
            }
            catch (RpcException)
            {
                // Already a gRPC status, such as Unauthenticated or PermissionDenied from
                // AuthorizationInterceptor, and reported where it was thrown: it reaches the caller
                // with its own status code and message.
                throw;
            }
            catch (Exception x)
            {
                // Nothing handled this one, so it is reported here, once: the SERVER span is marked
                // as failed and one ERROR line is logged. It reaches the caller as Internal with the
                // exception's message, URLs redacted.
                Obs.RecordError(_Logger, x, "unhandled exception in gRPC method");
                throw new RpcException(new Status(StatusCode.Internal, Obs.ErrorText(x)));
            }
        }
    }
}
