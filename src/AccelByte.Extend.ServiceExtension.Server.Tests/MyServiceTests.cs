// Copyright (c) 2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Grpc.Core;
using OpenTelemetry.Context.Propagation;
using Xunit;

using AccelByte.Extend.ServiceExtension.Server.Observability;
using AccelByte.Extend.ServiceExtension.Server.Services;

namespace AccelByte.Extend.ServiceExtension.Server.Tests
{
    /// <summary>How Join publishes the event and reports a failed publish.</summary>
    public class MyServiceTests
    {
        private sealed class FakePublisher : IAsyncMessagingPublisher
        {
            public Exception? Failure { get; set; }

            public string? Topic { get; private set; }

            public Dictionary<string, string>? Metadata { get; private set; }

            public bool IsEnabled => true;

            public Task PublishMessageAsync(string topic, object body, Dictionary<string, string>? metaData)
            {
                Topic = topic;
                Metadata = metaData;
                return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
            }
        }

        public MyServiceTests()
        {
            // What AddExtendObservability installs at startup.
            OpenTelemetry.Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator(new TextMapPropagator[]
            {
                new TraceContextPropagator(),
                new BaggagePropagator(),
            }));
        }

        [Fact]
        public async Task Join_puts_the_trace_context_in_the_message_metadata()
        {
            using var spans = new SpanCollector();
            var publisher = new FakePublisher();
            var service = new MyService(new ListLogger<MyService>(), null!, publisher);

            using (var request = Obs.StartSpan("test.request"))
            {
                await service.Join(new JoinRequest { PlayerId = "p-1" }, null!);

                Assert.Equal(MyService.PlayerJoinedTopic, publisher.Topic);
                Assert.Equal("p-1", publisher.Metadata!["PlayerId"]);
                Assert.Contains(request!.TraceId.ToHexString(), publisher.Metadata!["traceparent"]);
            }
        }

        [Fact]
        public async Task A_failed_publish_reaches_the_caller_as_on_master_and_is_reported_once()
        {
            using var spans = new SpanCollector();
            var serviceLog = new ListLogger<MyService>();
            var interceptorLog = new ListLogger<ExceptionHandlingInterceptor>();
            var failure = new InvalidOperationException("publisher down");
            var service = new MyService(serviceLog, null!, new FakePublisher { Failure = failure });
            var interceptor = new ExceptionHandlingInterceptor(interceptorLog);

            using (Obs.StartSpan("test.request"))
            {
                // Through the interceptor, as in the app: Internal with the publisher's message.
                var thrown = await Assert.ThrowsAsync<RpcException>(() => interceptor.UnaryServerHandler<JoinRequest, JoinResponse>(
                    new JoinRequest { PlayerId = "p-1" }, null!, (req, ctx) => service.Join(req, ctx)));
                Assert.Equal(StatusCode.Internal, thrown.StatusCode);
                Assert.Equal("publisher down", thrown.Status.Detail);
            }

            Assert.Empty(serviceLog.Entries);
            Assert.Equal(LogLevel.Error, Assert.Single(interceptorLog.Entries).Level);
            var span = Assert.Single(spans.Stopped);
            Assert.Equal(ActivityStatusCode.Error, span.Status);
            Assert.Equal(MyService.PlayerJoinedTopic, span.GetTagItem(Telemetry.MessagingDestinationName));
        }

        [Fact]
        public void A_gRPC_client_call_span_is_named_like_otelgrpc_names_it()
        {
            using var activity = new Activity("POST").Start();
            var request = new HttpRequestMessage(HttpMethod.Post,
                "http://localhost:5281/accelbyte.extend.async_messaging.AsyncMessagingPublisherService/PublishMessage")
            {
                Content = new ByteArrayContent(Array.Empty<byte>()),
            };
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/grpc");

            ServiceCollectionExtensions.EnrichGrpcClientSpan(activity, request);

            Assert.Equal("accelbyte.extend.async_messaging.AsyncMessagingPublisherService/PublishMessage", activity.DisplayName);
            Assert.Equal("grpc", activity.GetTagItem(Telemetry.RpcSystem));
            Assert.Equal("accelbyte.extend.async_messaging.AsyncMessagingPublisherService", activity.GetTagItem(Telemetry.RpcService));
            Assert.Equal("PublishMessage", activity.GetTagItem(Telemetry.RpcMethod));
        }

        [Fact]
        public void A_plain_HTTP_client_span_is_left_alone()
        {
            using var activity = new Activity("GET").Start();
            var request = new HttpRequestMessage(HttpMethod.Get, "http://localhost/cloudsave/v1/x");

            ServiceCollectionExtensions.EnrichGrpcClientSpan(activity, request);

            Assert.Equal("GET", activity.DisplayName);
            Assert.Null(activity.GetTagItem(Telemetry.RpcSystem));
        }
    }
}
