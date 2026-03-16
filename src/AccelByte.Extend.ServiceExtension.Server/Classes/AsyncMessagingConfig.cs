// Copyright (c) 2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System;

namespace AccelByte.Extend.ServiceExtension.Server
{
    public class AsyncMessagingConfig
    {
        public string Host { get; set; } = "";

        public int Port { get; set; } = 7474;

        public bool Enabled { get; set; } = true;

        public void ReadEnvironmentVariables()
        {
            string? amHost = Environment.GetEnvironmentVariable("ASYNC_MESSAGING_PUBLISHER_GRPC_HOST");
            if ((amHost != null) && (amHost.Trim() != ""))
                Host = amHost.Trim();

            if (!(Host.StartsWith("http://") || Host.StartsWith("https://")))
                Host = $"http://{Host}";

            string? amPort = Environment.GetEnvironmentVariable("ASYNC_MESSAGING_PUBLISHER_GRPC_PORT");
            if ((amPort != null) && (amPort.Trim() != ""))
                Port = int.Parse(amPort.Trim());

            string? amEnabled = Environment.GetEnvironmentVariable("ASYNC_MESSAGING_PUBLISHER_ENABLED");
            if ((amEnabled != null) && (amEnabled.Trim() != ""))
                Enabled = amEnabled.Trim().ToLower() == "true";
        }
    }
}
