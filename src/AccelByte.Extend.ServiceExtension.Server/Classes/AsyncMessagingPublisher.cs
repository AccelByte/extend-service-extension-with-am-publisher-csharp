// Copyright (c) 2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using AccelByte.Extend.AsyncMessaging;
using Grpc.Net.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

using AccelByte.Extend.ServiceExtension.Server.Observability;

namespace AccelByte.Extend.ServiceExtension.Server
{
    public class AsyncMessagingPublisher : IAsyncMessagingPublisher
    {
        private readonly ILogger<AsyncMessagingPublisher> _Logger;

        private readonly AsyncMessagingConfig _Config;

        private readonly GrpcChannel _Channel;

        private readonly AsyncMessagingPublisherService.AsyncMessagingPublisherServiceClient _Client;

        public bool IsEnabled { get => _Config.Enabled; }

        public AsyncMessagingPublisher(IConfiguration config, ILogger<AsyncMessagingPublisher> logger)
        {
            _Logger = logger;

            AsyncMessagingConfig? amConfig = config.GetSection("AsyncMessaging").Get<AsyncMessagingConfig>();
            if (amConfig == null)
                throw new Exception("Missing Async Messaging configuration section.");
            amConfig.ReadEnvironmentVariables();
            _Config = amConfig;

            string amAddress = $"{amConfig.Host}:{amConfig.Port}";
            _Channel = GrpcChannel.ForAddress(amAddress);

            _Client = new AsyncMessagingPublisherService.AsyncMessagingPublisherServiceClient(_Channel);
        }

        public async Task PublishMessageAsync(string topic, object body, Dictionary<string, string>? metaData)
        {
            string messageBody = JsonSerializer.Serialize(body);
            var message = new PublishMessageRequest() { Topic = topic, Body = messageBody };
            if (metaData != null)
                message.Metadata.Add(metaData);

            if (IsEnabled)
                await _Client.PublishMessageAsync(message);
            else
            {
                // The body is not logged: it is message content, which may hold player data.
                using (_Logger.BeginScope(new Dictionary<string, object?>
                {
                    [Telemetry.MessagingDestinationName] = topic,
                }))
                {
                    _Logger.LogInformation("publishing disabled, message not published");
                }
            }
        }
    }
}
