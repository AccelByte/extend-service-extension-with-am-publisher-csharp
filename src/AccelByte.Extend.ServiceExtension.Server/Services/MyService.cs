// Copyright (c) 2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Grpc.Core;
using AccelByte.Sdk.Api;
using AccelByte.Extend.ServiceExtension.Server.Model;
using AccelByte.Extend.ServiceExtension.Server.Observability;

namespace AccelByte.Extend.ServiceExtension.Server.Services
{
    public class MyService : Service.ServiceBase
    {
        public const string PlayerJoinedTopic = "PlayerJoined";

        private readonly ILogger<MyService> _Logger;

        private readonly IAccelByteServiceProvider _ABProvider;

        private readonly IAsyncMessagingPublisher _Publisher;

        public MyService(
            ILogger<MyService> logger,
            IAccelByteServiceProvider abProvider,
            IAsyncMessagingPublisher publisher)
        {
            _Logger = logger;
            _ABProvider = abProvider;
            _Publisher = publisher;
        }

        public override async Task<JoinResponse> Join(JoinRequest request, ServerCallContext context)
        {
            var eventData = new PlayerJoinedEvent()
            {
                EventType = "PlayerJoined",
                PlayerId = request.PlayerId,
                Timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fffK") //RFC3339
            };

            // The metadata carries this request's trace context, so a consumer can link its handling
            // of the message back to this request.
            var metadata = Obs.InjectCarrier();
            metadata["PlayerId"] = request.PlayerId;

            try
            {
                await _Publisher.PublishMessageAsync(PlayerJoinedTopic, eventData, metadata);
            }
            catch (Exception)
            {
                // Rethrown unchanged, so the caller gets what it always got (Internal, with the
                // publisher's message). ExceptionHandlingInterceptor reports it, once; the topic tag
                // tells which publish failed.
                Obs.CurrentSpan()?.SetTag(Telemetry.MessagingDestinationName, PlayerJoinedTopic);
                throw;
            }

            return new JoinResponse();
        }

        public override async Task<CheckResponse> Check(CheckRequest request, ServerCallContext context)
        {
            string storeKey = $"player_joined_event_{request.PlayerId}";

            try
            {
                _ = await _ABProvider.Sdk.Cloudsave.AdminGameRecord.AdminGetGameRecordHandlerV1Op
                    .ExecuteAsync(storeKey, _ABProvider.Sdk.Namespace);
                return await Task.FromResult(new CheckResponse()
                {
                    Status = "joined"
                });
            }
            catch
            {
                return await Task.FromResult(new CheckResponse()
                {
                    Status = "data not found"
                });
            }
        }
    }
}
