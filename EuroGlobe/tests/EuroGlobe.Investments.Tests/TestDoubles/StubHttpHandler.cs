using System.Net;
using System.Text;

namespace EuroGlobe.Investments.Tests.TestDoubles;

// Answers every request with a fixed status and body and remembers the requested URLs; never touches the network.
internal sealed class StubHttpHandler(HttpStatusCode status, string body, string mediaType = "application/json") : HttpMessageHandler
{
    public List<Uri> Requests { get; } = [];

    public static HttpClient Client(string baseUrl, HttpStatusCode status, string body, out StubHttpHandler handler, string mediaType = "application/json")
    {
        handler = new StubHttpHandler(status, body, mediaType);
        return new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request.RequestUri!);

        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType)
        });
    }
}
