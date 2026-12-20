using Azure.Core;
using Azure.Core.Pipeline;

namespace Bicep.Extension.Fabric.Tests;

internal sealed class OfflinePolicy(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpPipelinePolicy, IDisposable
{
    // An unsigned test token with only an expiry; the SDK parses it before dispatch.
    public const string TestToken = "eyJhbGciOiJub25lIn0.eyJleHAiOjQxMDI0NDQ4MDB9.";

    private readonly HttpClientTransport transport = new(new OfflineHandler(respond));
    public int Calls { get; private set; }

    public override void Process(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
        => throw new NotSupportedException();

    public override ValueTask ProcessAsync(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
    {
        Calls++;
        return transport.ProcessAsync(message);
    }

    public void Dispose() => transport.Dispose();

    private sealed class OfflineHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
