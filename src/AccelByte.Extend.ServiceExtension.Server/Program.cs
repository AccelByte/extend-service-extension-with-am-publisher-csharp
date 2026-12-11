// Copyright (c) 2023-2025 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System;
using System.Collections.Generic;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;

using Prometheus;
using AccelByte.Extend.ServiceExtension.Server.Observability;
using AccelByte.Extend.ServiceExtension.Server.Services;

namespace AccelByte.Extend.ServiceExtension.Server
{
    public class Program
    {
        public static int Main(string[] args)
        {
            // Not Telemetry.ServiceName: the metrics label keeps the value it had before the
            // observability standard, so existing dashboards still match it.
            string appServiceName = AppSettingConfigRepository.AppServiceName(
                Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME"));

            Metrics.DefaultRegistry.SetStaticLabels(new Dictionary<string, string>()
            {
                { "application", appServiceName }
            });

            var builder = WebApplication.CreateBuilder(args);
            builder.Configuration.AddEnvironmentVariables("ABSERVER_");
            builder.WebHost.ConfigureKestrel(opt =>
            {
                opt.AllowAlternateSchemes = true;
            });

            // JSON logs with trace_id and span_id. LOG_LEVEL applies to the app's own logs.
            builder.Logging.AddExtendLogging(
                Environment.GetEnvironmentVariable("LOG_FORMAT"),
                Environment.GetEnvironmentVariable("LOG_LEVEL"));

            bool enableAuthorization = builder.Configuration.GetValue<bool>("EnableAuthorization");
            string? strEnableAuth = Environment.GetEnvironmentVariable("PLUGIN_GRPC_SERVER_AUTH_ENABLED");
            if ((strEnableAuth != null) && (strEnableAuth != String.Empty))
                enableAuthorization = (strEnableAuth.Trim().ToLower() == "true");

            builder.Services
                .AddSingleton<IAccelByteServiceProvider, DefaultAccelByteServiceProvider>()
                .AddSingleton<IAsyncMessagingPublisher, AsyncMessagingPublisher>();

            // Tracing stays disabled until OTEL_EXPORTER_OTLP_ENDPOINT is set; the app starts
            // normally either way.
            builder.Services.AddExtendObservability(
                version: EnvOrDefault("APP_VERSION", "dev"),
                appType: Telemetry.AppTypeServiceExtension,
                agsNamespace: EnvOrDefault("AB_NAMESPACE", "accelbyte"));

            // Additional configuration is required to successfully run gRPC on macOS.
            // For instructions on how to configure Kestrel and gRPC clients on macOS, visit https://go.microsoft.com/fwlink/?linkid=2099682

            builder.Services.AddGrpcHealthChecks()
                .AddCheck("Health", () => HealthCheckResult.Healthy());

            builder.Services.AddGrpc((opts) =>
            {
                opts.Interceptors.Add<ExceptionHandlingInterceptor>();
                if (enableAuthorization)
                    opts.Interceptors.Add<AuthorizationInterceptor>();
                opts.Interceptors.Add<DebugLoggerServerInterceptor>();                
            });
            builder.Services.AddGrpcReflection();

            var app = builder.Build();
            app.UseGrpcMetrics();

            app.MapGrpcService<MyService>();
            app.MapGrpcReflectionService();
            app.MapGrpcHealthChecksService();
            app.MapMetrics();
            app.Run();
            return 0;
        }

        private static string EnvOrDefault(string name, string fallback)
        {
            string? value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }
    }
}