using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using XipHub.XipDrive.Sdk.Client;
using ClientSettings = XipHub.XipDrive.Sdk.Client.Configuration;

namespace XipHub.XipDrive.Sdk.Tests;

// The client: it starts only with a key a header can carry, calls https addresses and this
// machine's alone, sends the key only there, names itself and the version it is made from, follows
// no redirect, stops a call at its time and reads a refusal in the API's words.
public class ClientSpecs
{
    private const string Id = "01JCB5K2M3N4P5Q6R7S8T9V0W1";

    internal const string Refusal =
        "{\"error\":{\"code\":\"authentication_failed\",\"details\":[],\"request_id\":\"" + Id
        + "\",\"doc_url\":\"https://developer.xipdrive.com/docs/api/\"}}";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Item => Contract.Load().Example("getItem");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void RefusesToStartWithoutAKey(string key)
    {
        var refused = Assert.Throws<ArgumentException>(() => new XipDriveClient(key));

        Assert.Equal("xipdrive: no API key", refused.Message);
    }

    [Theory]
    [InlineData("http://api.xipdrive.com")]
    [InlineData("ftp://api.xipdrive.com")]
    [InlineData("http://localhost.example.com")]
    [InlineData("http://127.0.0.1.example.com")]
    [InlineData("https:api.xipdrive.com")]
    [InlineData("api.xipdrive.com")]
    [InlineData("not an address")]
    public void RefusesABaseUrlThatIsNotHttps(string url)
    {
        var refused = Assert.Throws<ArgumentException>(() => new XipDriveClient(StandIn.Key, url));

        Assert.Equal("xipdrive: the base URL is not https", refused.Message);
    }

    [Theory]
    [InlineData(null, "https://api.xipdrive.com/items/" + Id)]
    [InlineData("https://api.example.com/", "https://api.example.com/items/" + Id)]
    [InlineData("http://localhost:8080", "http://localhost:8080/items/" + Id)]
    [InlineData("http://127.0.0.1:3000", "http://127.0.0.1:3000/items/" + Id)]
    [InlineData("http://[::1]:3000", "http://[::1]:3000/items/" + Id)]
    public async Task CallsTheApisOwnAddressUnlessGivenAnotherAndSendsTheKeyThere(string baseUrl, string called)
    {
        var standIn = new StandIn(200, Item);

        await standIn.Client(baseUrl).GetItemAsync(Id, Cancel);

        var sent = Assert.Single(standIn.Requests);
        Assert.Equal(called, sent.Address.AbsoluteUri);
        Assert.Equal(new[] { "Bearer " + StandIn.Key }, sent.Values("Authorization"));
    }

    [Theory]
    [InlineData("qz9k\r\nmore")]
    [InlineData("qz9k\n")]
    [InlineData("qz9k\u00e4")]
    public async Task RefusesAHeaderValueARequestCannotCarryWithNothingSent(string key)
    {
        var standIn = new StandIn(200, Item);

        var refused = await Assert.ThrowsAsync<ArgumentException>(
            () => standIn.Client().CreateUploadAsync(key, new XipHub.XipDrive.Sdk.Model.CreateUpload(1, "text/plain"), Cancel));

        Assert.Contains("Idempotency-Key", refused.Message);
        Assert.DoesNotContain("qz9k", refused.Message);
        Assert.Empty(standIn.Requests);
    }

    [Fact]
    public async Task EachRequestCarriesTheKeyTheVersionAndTheSdksName()
    {
        var standIn = new StandIn(200, Item);

        await standIn.Client().GetItemAsync(Id, Cancel);

        var sent = Assert.Single(standIn.Requests);
        Assert.Equal(new[] { "Bearer " + StandIn.Key }, sent.Values("Authorization"));
        Assert.Equal(new[] { ApiVersion.Value }, sent.Values("Xip-Version"));
        Assert.Equal(new[] { "xipdrive-dotnet/" + ClientSettings.Version }, sent.Values("User-Agent"));
    }

    [Theory]
    [InlineData("https://api.xipdrive.com/items", "Bearer " + StandIn.Key)]
    [InlineData("http://api.xipdrive.com/items", null)]
    [InlineData("https://api.xipdrive.com.example.com/items", null)]
    [InlineData("https://api.xipdrive.com:8443/items", null)]
    [InlineData("https://example.com/items", null)]
    public async Task TheKeyGoesNowhereButTheApi(string address, string authorization)
    {
        var standIn = new StandIn(200);
        using var sending = new HttpMessageInvoker(
            new Signer("https://api.xipdrive.com", StandIn.Key, standIn));
        using var request = new HttpRequestMessage(HttpMethod.Get, address);

        await sending.SendAsync(request, Cancel);

        var expected = authorization == null ? Array.Empty<string>() : new[] { authorization };
        Assert.Equal(expected, standIn.Requests[0].Values("Authorization"));
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public async Task ARequestsOwnAuthorizationGivesWayToTheKey()
    {
        var standIn = new StandIn(200);
        using var sending = new HttpMessageInvoker(
            new Signer("https://api.xipdrive.com", StandIn.Key, standIn));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.xipdrive.com/items");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer another");

        await sending.SendAsync(request, Cancel);

        Assert.Equal(new[] { "Bearer " + StandIn.Key }, standIn.Requests[0].Values("Authorization"));
    }

    [Fact]
    public void FollowsNoRedirectWhateverTheHandlerIsToldToDo()
    {
        HttpClientHandler configured = null;

        using var client = new XipDriveClient(StandIn.Key, configure: handler =>
        {
            handler.AllowAutoRedirect = true;
            configured = handler;
        });

        Assert.False(configured.AllowAutoRedirect);
    }

    // The address is compared as it was sent: one an address's own reader would write another way
    // still comes back byte for byte.
    [Theory]
    [InlineData("https://storage.example.com/content?signature=example")]
    [InlineData("https://storage.example.com:443/a%2Fb/%7E?signature=ex%2Bample&x=%20")]
    public async Task AFilesContentIsAnsweredAsTheAddressItsRedirectNames(string address)
    {
        var standIn = new StandIn(new Answer(302, Location: address));

        var content = await standIn.Client().GetFileContentAsync(Id, cancellationToken: Cancel);

        Assert.Equal(address, content);
        var sent = Assert.Single(standIn.Requests);
        Assert.Equal("https://api.xipdrive.com/files/" + Id + "/content", sent.Address.AbsoluteUri);
    }

    [Theory]
    [InlineData(302)]
    [InlineData(200)]
    [InlineData(204)]
    [InlineData(301)]
    [InlineData(303)]
    [InlineData(307)]
    [InlineData(308)]
    [InlineData(403)]
    [InlineData(500)]
    public async Task ADownloadsAnswerThatNamesNoAddressIsAnErrorThatQuotesNothing(int status)
    {
        var standIn = new StandIn(status, status == 204 ? "" : "https://storage.example.com/a?signature=example");

        var thrown = await Assert.ThrowsAsync<ApiException>(
            () => standIn.Client().GetFileContentAsync(Id, cancellationToken: Cancel));

        Assert.Equal("The answer could not be read.", thrown.Message);
        Assert.Equal(status, thrown.ErrorCode);
        Assert.Null(thrown.ErrorContent);
        Assert.Null(thrown.Headers);
        Assert.Null(thrown.InnerException);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(307)]
    public async Task ARedirectWhereNoneIsAnAnswerIsAnError(int status)
    {
        var standIn = new StandIn(new Answer(status, Location: "https://example.com/elsewhere"));

        var thrown = await Assert.ThrowsAsync<ApiException>(() => standIn.Client().GetItemAsync(Id, Cancel));

        Assert.Equal(status, thrown.ErrorCode);
        Assert.Single(standIn.Requests);
    }

    [Fact]
    public void ACallWaitsNinetySecondsUnlessToldAnotherTime()
    {
        using var usual = new XipDriveClient(StandIn.Key);
        using var shorter = new XipDriveClient(StandIn.Key, timeout: TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(90), usual.Configuration.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(5), shorter.Configuration.Timeout);
    }

    [Fact]
    public async Task ACallWhoseAnswerNeverComesStopsAtItsTime()
    {
        var standIn = new StandIn(new Answer(0, Never: true));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => standIn.Client(timeout: TimeSpan.FromMilliseconds(50)).GetItemAsync(Id, Cancel));
    }

    [Fact]
    public async Task ARefusalIsReadInTheApisWords()
    {
        var standIn = new StandIn(401, Refusal);

        var thrown = await Assert.ThrowsAsync<ApiException>(() => standIn.Client().GetItemAsync(Id, Cancel));

        Assert.Equal(401, thrown.ErrorCode);
        Assert.Equal("authentication_failed", thrown.Refusal().Code);
        Assert.Equal("Error calling GetItem: 401", thrown.Message);
    }

    [Fact]
    public async Task AnAnswerThatIsNoRefusalLeavesNothingButItsStatus()
    {
        var bodies = new[]
        {
            "",
            "null",
            "[]",
            "{}",
            "<html>signature=example</html>",
            "{\"message\":\"signature=example\"}",
            "{\"error\":{\"code\":\"signature=example\"}}",
            Refusal.Replace("\"details\":[]", "\"details\":[{}]"),
            Refusal + " signature=example",
        };
        foreach (var status in new[] { 301, 307, 400, 401, 404, 429, 500, 502, 503 })
        {
            foreach (var body in bodies)
            {
                var standIn = new StandIn(
                    new Answer(status, body, Location: "https://storage.example.com/a?signature=example"));

                var thrown = await Assert.ThrowsAsync<ApiException>(
                    () => standIn.Client().GetItemAsync(Id, Cancel));

                Assert.Equal("The answer could not be read.", thrown.Message);
                Assert.Equal(status, thrown.ErrorCode);
                Assert.Null(thrown.ErrorContent);
                Assert.Null(thrown.Headers);
                Assert.Null(thrown.InnerException);
                Assert.Null(thrown.Refusal());
            }
        }
    }

    [Fact]
    public void TheGeneratedErrorFactoryKeepsNoOtherAnswerEither()
    {
        var answer = new ApiResponse<object>(
            HttpStatusCode.BadGateway, new Multimap<string, string>(), null, "<html>signature=example</html>");

        var thrown = Assert.IsType<ApiException>(ClientSettings.DefaultExceptionFactory("GetItem", answer));

        Assert.Equal("The answer could not be read.", thrown.Message);
        Assert.Equal(502, thrown.ErrorCode);
        Assert.Null(thrown.ErrorContent);
        Assert.Null(thrown.Headers);
    }
}
