// Copyright (c) 2023-2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System;

using AccelByte.Sdk.Core.Logging;
using AccelByte.Sdk.Core.Repository;

namespace AccelByte.Extend.ServiceExtension.Server
{
    public class AppSettingConfigRepository : IConfigRepository
    {
        public string BaseUrl { get; set; } = "";

        public string ClientId { get; set; } = "";

        public string ClientSecret { get; set; } = "";

        public string AppName { get; set; } = "";

        public string TraceIdVersion { get; set; } = "";

        public string Namespace { get; set; } = "";

        public bool EnableTraceId { get; set; } = false;

        public bool EnableUserAgentInfo { get; set; } = false;

        public string ResourceName { get; set; } = "";

        public string ServiceName { get; set; } = "";        

        public IHttpLogger? Logger { get; set; } = null;

        /// <summary>
        /// The app's name outside tracing: the Prometheus <c>application</c> label, and
        /// <see cref="ServiceName"/> (which the AccelByte SDK does not read). Unchanged from before
        /// the observability standard, so existing dashboards and alerts still match the label.
        /// Only the trace <c>service.name</c> (<c>Telemetry.ServiceName</c>) is
        /// <c>OTEL_SERVICE_NAME</c> as given.
        /// </summary>
        /// <remarks>
        /// Empty counts as unset, as in <c>Telemetry.ResolveServiceName</c>: .env.template ships
        /// <c>OTEL_SERVICE_NAME=</c>, which must not give <c>extend-app-seam-</c>.
        /// </remarks>
        public static string AppServiceName(string? otelServiceName) =>
            string.IsNullOrWhiteSpace(otelServiceName)
                ? "extend-app-service-extension-with-am-publisher"
                : $"extend-app-seam-{otelServiceName.Trim().ToLower()}";

        public void ReadEnvironmentVariables()
        {
            string? abBaseUrl = Environment.GetEnvironmentVariable("AB_BASE_URL");
            if ((abBaseUrl != null) && (abBaseUrl.Trim() != ""))
                BaseUrl = abBaseUrl.Trim();

            string? abClientId = Environment.GetEnvironmentVariable("AB_CLIENT_ID");
            if ((abClientId != null) && (abClientId.Trim() != ""))
                ClientId = abClientId.Trim();

            string? abClientSecret = Environment.GetEnvironmentVariable("AB_CLIENT_SECRET");
            if ((abClientSecret != null) && (abClientSecret.Trim() != ""))
                ClientSecret = abClientSecret.Trim();

            string? abNamespace = Environment.GetEnvironmentVariable("AB_NAMESPACE");
            if ((abNamespace != null) && (abNamespace.Trim() != ""))
                Namespace = abNamespace.Trim();

            ServiceName = AppServiceName(Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME"));

            string? appResourceName = Environment.GetEnvironmentVariable("APP_RESOURCE_NAME");
            if (appResourceName == null)
                appResourceName = "SERVICEEXTENSIONEXTENDAPP";
            ResourceName = appResourceName;
        }
    }
}
