using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Xunit;
using XipHub.XipDrive.Sdk.Client;
using XipHub.XipDrive.Sdk.Model;

namespace XipHub.XipDrive.Sdk.Tests;

// What is sent and what is read: an answer that has gained a member or a value is still read, a
// member set to null is sent apart from one left out, a part's upload address isn't printed, and an
// answer that can't be read is quoted by no error.
public class AnswersSpecs
{
    private const string Id = "01JCB5K2M3N4P5Q6R7S8T9V0W1";
    private const string At = "2026-11-02T14:05:09.123Z";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // The document's example of an operation's answer, to change as a spec needs.
    private static JObject Example(string operationId) =>
        (JObject)Contract.Parsed(Contract.Load().Example(operationId));

    private static JToken SentBody(StandIn standIn, int index) => Contract.Parsed(standIn.Requests[index].Body);

    private static CompleteFileUpload Upload(string docTypeId = null) => new CompleteFileUpload(
        "notes.txt",
        new List<CompleteFileUploadPartsInner> { new CompleteFileUploadPartsInner(1, "example") },
        docTypeId);

    [Fact]
    public async Task AnAnswerThatGainsAMemberAndAValueIsRead()
    {
        var body = Example("getItem");
        body["type"] = "shortcut";
        body["parent_id"] = null;
        body["scan"] = "quarantined";
        body["starred"] = true;

        var item = await new StandIn(200, body.ToString()).Client().GetItemAsync(Id, Cancel);

        Assert.Equal("shortcut", item.Type);
        Assert.Equal("quarantined", item.Scan);
        Assert.Null(item.ParentId);
    }

    [Fact]
    public async Task AFoldersSizeOfNullIsRead()
    {
        var body = Example("getItem");
        body["type"] = "folder";
        body["size_bytes"] = null;
        body["media_type"] = null;

        var item = await new StandIn(200, body.ToString()).Client().GetItemAsync(Id, Cancel);

        Assert.Null(item.SizeBytes);
        Assert.Null(item.MediaType);
    }

    [Fact]
    public async Task ASizePastThirtyTwoBitsIsReadAndSent()
    {
        const long size = 3_000_000_000;
        var file = Example("getItem");
        file["size_bytes"] = size;
        var opened = Example("createFileUpload");
        opened["size_bytes"] = size;
        var upload = new StandIn(201, opened.ToString());

        var item = await new StandIn(200, file.ToString()).Client().GetItemAsync(Id, Cancel);
        var read = await upload.Client().CreateFileUploadAsync("open-1", new CreateUpload(size, "text/plain"), Cancel);

        Assert.Equal(size, item.SizeBytes);
        Assert.Equal(size, read.SizeBytes);
        Assert.Equal(size, (long)SentBody(upload, 0)["size_bytes"]);
    }

    [Fact]
    public async Task AnEventOfATypeTheSdkWasMadeBeforeIsReadWithItsDataAsItCame()
    {
        var body = "{\"id\":\"" + Id + "\",\"type\":\"file.signed\",\"api_version\":\"2026-09-26\","
            + "\"created_at\":\"" + At + "\",\"data\":{\"file_id\":\"" + Id + "\",\"signed_at\":\"" + At + "\"}}";

        var read = await new StandIn(200, body).Client().GetEventAsync(Id, Cancel);

        Assert.Equal("file.signed", read.Type);
        var data = (JObject)read.Data;
        Assert.Equal(Id, (string)data["file_id"]);
        // A string that looks like a time is still the string.
        Assert.Equal(JTokenType.String, data["signed_at"].Type);
        Assert.Equal(At, (string)data["signed_at"]);
    }

    [Fact]
    public async Task TheAuditTrailsLinesAreAnsweredAsTheyCame()
    {
        var lines = "{\"kind\":\"event\",\"seq\":41}\n{\"kind\":\"checkpoint\",\"seq\":41}\n";

        Assert.Equal(lines, await new StandIn(200, lines).Client().ListAuditEventsAsync(40, 500, Cancel));
        Assert.Equal("", await new StandIn(200, "").Client().ListAuditEventsAsync(41, 500, Cancel));
    }

    [Theory]
    [InlineData("<html>signature=example</html>")]
    [InlineData("{\"kind\":\"event\",\"seq\":41}\nsignature=example\n")]
    [InlineData("{\"kind\":\"event\",\"seq\":41} signature=example\n")]
    [InlineData("\"signature=example\"")]
    public async Task AnAnswerThatIsNoAuditTrailIsAnErrorThatQuotesNothing(string body)
    {
        var thrown = await Assert.ThrowsAsync<ApiException>(
            () => new StandIn(200, body).Client().ListAuditEventsAsync(40, 500, Cancel));

        Assert.Equal("The answer could not be read.", thrown.Message);
        Assert.Null(thrown.ErrorContent);
        Assert.Null(thrown.InnerException);
    }

    [Fact]
    public async Task AnAnswerWithMoreAfterItsJsonIsNotRead()
    {
        var body = Contract.Load().Example("getItem") + "signature=example";

        var thrown = await Assert.ThrowsAsync<ApiException>(
            () => new StandIn(200, body).Client().GetItemAsync(Id, Cancel));

        Assert.Equal("The answer could not be read.", thrown.Message);
        Assert.Null(thrown.ErrorContent);
        Assert.Null(thrown.InnerException);
    }

    [Fact]
    public async Task AKeywordOfEveryKindIsReadAndOfOneTheSdkWasMadeBefore()
    {
        var body = Example("listKeywords");
        body["data"] = new JArray(
            new JObject { ["id"] = Id, ["name"] = "Amount", ["kind"] = "money", ["currency"] = "USD" },
            new JObject
            {
                ["id"] = Id,
                ["name"] = "State",
                ["kind"] = "list",
                ["options"] = new JArray(new JObject { ["id"] = Id, ["name"] = "Open" }),
            },
            new JObject { ["id"] = Id, ["name"] = "Stars", ["kind"] = "rating" });

        var keywords = await new StandIn(200, body.ToString()).Client().ListKeywordsAsync(cancellationToken: Cancel);

        Assert.Equal("USD", keywords.Data[0].Currency);
        Assert.Equal("Open", keywords.Data[1].Options[0].Name);
        Assert.Equal("rating", keywords.Data[2].Kind);
    }

    [Fact]
    public async Task AFilesKeywordIsItsValueOrItsMask()
    {
        var body = "{\"values\":["
            + "{\"keyword_id\":\"" + Id + "\",\"name\":\"Amount\",\"kind\":\"money\","
            + "\"value\":{\"amount_minor\":1250,\"currency\":\"USD\"}},"
            + "{\"keyword_id\":\"" + Id + "\",\"name\":\"Account\",\"kind\":\"text\","
            + "\"masked\":\"0001\"}]}";

        var keywords = await new StandIn(200, body).Client().GetFileKeywordsAsync(Id, Cancel);

        var money = (JObject)keywords.Values[0].Value;
        Assert.Equal(1250, (long)money["amount_minor"]);
        Assert.Equal("USD", (string)money["currency"]);
        Assert.Equal("0001", keywords.Values[1].Masked);
        Assert.Null(keywords.Values[1].Value);
    }

    [Fact]
    public async Task AKeywordsValueIsSentAsItIsGiven()
    {
        var standIn = new StandIn(200, "{\"values\":[]}");

        await standIn.Client().SetFileKeywordsAsync(
            Id,
            "set-1",
            new SetKeywords(new List<SetKeywordsSetInner>
            {
                new SetKeywordsSetInner(Id, "AC0001"),
                new SetKeywordsSetInner(Id, 12),
                new SetKeywordsSetInner(Id, new Dictionary<string, object>
                {
                    ["amount_minor"] = 1250,
                    ["currency"] = "USD",
                }),
            }),
            Cancel);

        var set = SentBody(standIn, 0)["set"];
        Assert.Equal("AC0001", (string)set[0]["value"]);
        Assert.Equal(12, (int)set[1]["value"]);
        Assert.Equal(1250, (int)set[2]["value"]["amount_minor"]);
    }

    [Fact]
    public async Task ACompletedUploadNamesNoTypeOnlyWhenTold()
    {
        var standIn = new StandIn(201, Contract.Load().Example("completeFileUpload"));
        var client = standIn.Client();
        var none = Upload();
        none.DocTypeId = null;

        await client.CompleteFileUploadAsync(Id, "complete-1", Upload(), Cancel);
        await client.CompleteFileUploadAsync(Id, "complete-2", none, Cancel);
        await client.CompleteFileUploadAsync(Id, "complete-3", Upload(Id), Cancel);

        Assert.Null(SentBody(standIn, 0)["doc_type_id"]);
        Assert.Equal(JTokenType.Null, SentBody(standIn, 1)["doc_type_id"].Type);
        Assert.Equal(Id, (string)SentBody(standIn, 2)["doc_type_id"]);
    }

    [Fact]
    public async Task ATypeSetToNoneIsSentAsNull()
    {
        var standIn = new StandIn(200, "{\"values\":[]}");

        await standIn.Client().SetFileTypeAsync(Id, "type-1", new SetType(null), Cancel);

        var sent = (JObject)SentBody(standIn, 0);
        Assert.Equal(JTokenType.Null, sent["doc_type_id"].Type);
    }

    [Fact]
    public async Task APartsUploadAddressIsNotPrinted()
    {
        var body = Example("createFileUpload");
        body["parts"] = new JArray(new JObject
        {
            ["part_number"] = 1,
            ["url"] = "https://uploads.example.com/part-1?signature=example",
            ["expires_at"] = At,
        });

        var upload = await new StandIn(201, body.ToString()).Client()
            .CreateFileUploadAsync("open-1", new CreateUpload(1, "text/plain"), Cancel);

        var part = upload.Parts.Single();
        Assert.Equal("https://uploads.example.com/part-1?signature=example", part.Url);
        Assert.DoesNotContain("signature=example", upload.ToString());
        Assert.DoesNotContain("signature=example", part.ToString());
        Assert.Contains("Url: *", part.ToString());
    }

    [Theory]
    [InlineData("<html>signature=example</html>")]
    [InlineData("{\"id\":\"signature=example\"}")]
    [InlineData("")]
    [InlineData("null")]
    public async Task AnAnswerThatCannotBeReadIsQuotedByNoError(string body)
    {
        var thrown = await Assert.ThrowsAsync<ApiException>(
            () => new StandIn(200, body).Client().GetItemAsync(Id, Cancel));

        Assert.Equal("The answer could not be read.", thrown.Message);
        Assert.Equal(200, thrown.ErrorCode);
        Assert.Null(thrown.ErrorContent);
        Assert.Null(thrown.InnerException);
    }
}
