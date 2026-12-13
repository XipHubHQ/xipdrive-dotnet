using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace XipHub.XipDrive.Sdk.Tests;

/// <summary>A request the stand-in was given, its headers and body as they went out.</summary>
internal sealed class Sent
{
    private readonly Dictionary<string, string[]> headers;

    public Sent(HttpRequestMessage request, string body)
    {
        Request = request;
        Method = request.Method.Method;
        Address = request.RequestUri;
        Body = body;
        headers = request.Headers
            .Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(header => header.Key, header => header.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The request itself, as it is once the call is over.</summary>
    public HttpRequestMessage Request { get; }

    public string Method { get; }

    public Uri Address { get; }

    public string Body { get; }

    /// <summary>The values a header went out with: none where it didn't.</summary>
    public string[] Values(string name) =>
        headers.TryGetValue(name, out var values) ? values : Array.Empty<string>();
}

/// <summary>What the stand-in answers a request with.</summary>
internal sealed record Answer(
    int Status, string Body = "", Exception Throws = null, string Location = null, bool Never = false);

/// <summary>
/// Answers the SDK's requests in place of the API: a handler that keeps each request it is given,
/// and answers with the next of its answers, then with the last. Nothing it does reaches a network.
/// </summary>
internal sealed class StandIn : HttpMessageHandler
{
    internal const string Key = "xd_key_live_example";

    private readonly Answer[] answers;
    private readonly List<Sent> requests = new List<Sent>();

    public StandIn(params Answer[] answers)
    {
        this.answers = answers;
    }

    public StandIn(int status, string body = "")
        : this(new Answer(status, body))
    {
    }

    public IReadOnlyList<Sent> Requests
    {
        get
        {
            lock (requests)
            {
                return requests.ToList();
            }
        }
    }

    /// <summary>A client whose every request comes here.</summary>
    public XipDriveClient Client(string baseUrl = null, TimeSpan? timeout = null) =>
        new XipDriveClient(Key, baseUrl, timeout, this);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Answer answer;
        lock (requests)
        {
            answer = answers[Math.Min(requests.Count, answers.Length - 1)];
            requests.Add(new Sent(request, body));
        }
        if (answer.Never)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        if (answer.Throws != null)
        {
            throw answer.Throws;
        }

        var response = new HttpResponseMessage((HttpStatusCode)answer.Status)
        {
            RequestMessage = request,
            Content = new StringContent(answer.Body, Encoding.UTF8, "application/json"),
        };
        if (answer.Location != null)
        {
            response.Headers.TryAddWithoutValidation("Location", answer.Location);
        }
        return response;
    }
}
