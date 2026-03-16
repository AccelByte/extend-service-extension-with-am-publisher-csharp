// Copyright (c) 2026 AccelByte Inc. All Rights Reserved.
// This is licensed software from AccelByte Inc, for limitations
// and restrictions contact your company contract manager.

using System.Collections.Generic;
using System.Threading.Tasks;

namespace AccelByte.Extend.ServiceExtension.Server
{
    public interface IAsyncMessagingPublisher
    {
        bool IsEnabled { get; }

        Task PublishMessageAsync(string topic, object body, Dictionary<string, string>? metaData);
    }
}
