using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using XipHub.XipDrive.Sdk.Api;
using XipHub.XipDrive.Sdk.Client;
using XipHub.XipDrive.Sdk.Model;

namespace XipHub.XipDrive.Sdk.Tests;

// Each of the SDK's calls sends the request the API's document asks for: its method and path on the
// document's server, the key as a bearer token, the version, and every parameter and body as the
// document's schemas take them. The calls are typed by the SDK, so they compile only as the
// generated code allows, and each request they send is read against the document itself. The
// stand-in answers each with the document's own example, which the SDK reads.
public class ContractSpecs
{
    private const string Id = "01JCB5K2M3N4P5Q6R7S8T9V0W1";
    private const string At = "2026-11-02T14:05:09.100Z";
    private const string Location = "https://storage.example.com/content?signature=example";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // The settings the SDK reads and writes a body with.
    private static JsonSerializerSettings Settings =>
        new ApiClient("https://api.xipdrive.com").SerializerSettings;

    private static T Body<T>(string example) => JsonConvert.DeserializeObject<T>(example, Settings);

    // One request of each operation, with arguments the document takes and, where it takes a body,
    // the document's example of it.
    private static readonly Dictionary<string, Func<XipDriveClient, string, Task>> Calls =
        new Dictionary<string, Func<XipDriveClient, string, Task>>
        {
            ["getSpace"] = (client, example) => client.GetSpaceAsync(Id, Cancel),
            ["listSpaceItems"] = (client, example) =>
                client.ListSpaceItemsAsync(Id, 20, "cursor", cancellationToken: Cancel),
            ["listFolderItems"] = (client, example) =>
                client.ListFolderItemsAsync(Id, 20, endingBefore: "cursor", cancellationToken: Cancel),
            ["getItem"] = (client, example) => client.GetItemAsync(Id, Cancel),
            ["getFileContent"] = (client, example) => client.GetFileContentAsync(Id, "true", Cancel),
            ["listAuditEvents"] = (client, example) => client.ListAuditEventsAsync(41, 500, Cancel),
            ["getAuditPublicKey"] = (client, example) => client.GetAuditPublicKeyAsync(Cancel),
            ["listEvents"] = (client, example) =>
                client.ListEventsAsync(20, type: "space.changed", createdAtGte: At, createdAtLt: At, cancellationToken: Cancel),
            ["getEvent"] = (client, example) => client.GetEventAsync(Id, Cancel),
            ["redeliverEvent"] = (client, example) =>
                client.RedeliverEventAsync(Id, "redeliver-1", Body<RedeliverEvent>(example), Cancel),
            ["getFileKeywords"] = (client, example) => client.GetFileKeywordsAsync(Id, Cancel),
            ["listKeywords"] = (client, example) => client.ListKeywordsAsync(20, cancellationToken: Cancel),
            ["listDocTypes"] = (client, example) => client.ListDocTypesAsync(20, cancellationToken: Cancel),
            ["setFileKeywords"] = (client, example) =>
                client.SetFileKeywordsAsync(Id, "set-1", Body<SetKeywords>(example), Cancel),
            ["setFileType"] = (client, example) =>
                client.SetFileTypeAsync(Id, "type-1", Body<SetType>(example), Cancel),
            ["createUpload"] = (client, example) =>
                client.CreateUploadAsync("create-1", Body<CreateUpload>(example), Cancel),
            ["signUploadParts"] = (client, example) =>
                client.SignUploadPartsAsync(Id, "sign-1", Body<SignUploadParts>(example), Cancel),
            ["completeUpload"] = (client, example) =>
                client.CompleteUploadAsync(Id, "complete-1", Body<CompleteUpload>(example), Cancel),
            ["getPublication"] = (client, example) => client.GetPublicationAsync(Id, Cancel),
            ["createFileUpload"] = (client, example) =>
                client.CreateFileUploadAsync("open-1", Body<CreateUpload>(example), Cancel),
            ["signFileUploadParts"] = (client, example) =>
                client.SignFileUploadPartsAsync(Id, "sign-2", Body<SignUploadParts>(example), Cancel),
            ["completeFileUpload"] = (client, example) =>
                client.CompleteFileUploadAsync(Id, "complete-2", Body<CompleteFileUpload>(example), Cancel),
            ["listAutofillSets"] = (client, example) => client.ListAutofillSetsAsync(20, cancellationToken: Cancel),
            ["importAutofillSet"] = (client, example) =>
                client.ImportAutofillSetAsync(Id, "import-1", Body<ImportAutofill>(example), Cancel),
            ["getAutofillImport"] = (client, example) => client.GetAutofillImportAsync(Id, Id, Cancel),
            ["importZip"] = (client, example) => client.ImportZipAsync("import-2", Body<ImportZip>(example), Cancel),
            ["getImport"] = (client, example) => client.GetImportAsync(Id, Cancel),
        };

    [Fact]
    public void TheSdkHasACallForEveryOperationItOffersAndNoOther()
    {
        var offered = Sorted(Contract.Load().Offered().Select(operation => operation.Id));

        Assert.Equal(offered, Sorted(Calls.Keys));

        const string suffix = "WithHttpInfoAsync";
        var generated = typeof(XipDriveApi)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .Where(name => name.EndsWith(suffix, StringComparison.Ordinal))
            .Select(name => char.ToLowerInvariant(name[0]) + name.Substring(1, name.Length - suffix.Length - 1));
        Assert.Equal(offered, Sorted(generated));
    }

    [Fact]
    public void TheSdkNamesTheVersionTheDocumentIsTheOneXipVersionTakes()
    {
        var document = Contract.Load();

        Assert.Equal(ApiVersion.Value, document.Version);
        Assert.All(
            document.Offered(),
            operation => Assert.Empty(document.VersionRefused(operation, ApiVersion.Value)));
    }

    [Fact]
    public async Task EachCallSendsItsRequestAsTheDocumentAsksAndReadsItsExample()
    {
        var document = Contract.Load();
        foreach (var operation in document.Offered())
        {
            var standIn = new StandIn(new Answer(
                operation.Success,
                operation.Example,
                Location: operation.Success == 302 ? Location : null));

            await Calls[operation.Id](standIn.Client(), operation.RequestExample);

            var sent = Assert.Single(standIn.Requests);
            Assert.Equal(new[] { "Bearer " + StandIn.Key }, sent.Values("Authorization"));
            var (id, refused) = document.ReadRequest(sent, ApiVersion.Value);
            Assert.Equal(operation.Id, id);
            Assert.Empty(refused);
            Assert.Empty(document.ReadAnswer(operation, operation.Success, operation.Example));
        }
    }

    [Theory]
    [InlineData("space.changed", typeof(SpaceChangedEvent))]
    [InlineData("webhook.test", typeof(WebhookTestEvent))]
    public void EachBodyTheWebhooksPostIsTypedByTheSdk(string name, Type type)
    {
        var document = Contract.Load();
        Assert.Equal(new[] { "space.changed", "webhook.test" }, document.Webhooks.Keys);
        var example = document.WebhookExamples[name];

        var body = JsonConvert.DeserializeObject(example, type, Settings);
        var written = Contract.Parsed(JsonConvert.SerializeObject(body, Settings));

        Assert.Empty(document.Check(document.Webhooks[name], AsInstants(written, Contract.Parsed(example)), name));
        Assert.Equal(name, Body<Event>(example).Type);
    }

    // The reader is held to failing too: each thing the document refuses in a request or an answer
    // is refused, by name, so that a spec reading the SDK's requests as fitting can fail.

    [Fact]
    public void TheReaderRefusesWhatARequestGetsWrong()
    {
        var document = Contract.Load();
        using var request = new HttpRequestMessage(
            HttpMethod.Get, "https://api.xipdrive.com/folders/" + Id + "/items?limit=101&sort=name");
        request.Headers.Add("Xip-Version", "2025-01-01");

        var (id, refused) = document.ReadRequest(new Sent(request, ""), ApiVersion.Value);

        Assert.Equal("listFolderItems", id);
        Assert.Equal(
            new[]
            {
                "Authorization is not one bearer key",
                "Xip-Version is not " + ApiVersion.Value,
                "query limit is past its maximum of 100",
                "header Xip-Version is \"2025-01-01\", none of [\"" + document.Version + "\"]",
                "query sort is no parameter of listFolderItems",
            },
            refused);
    }

    [Fact]
    public void TheReaderRefusesWhatAnAnswerGetsWrong()
    {
        var document = Contract.Load();
        var getSpace = document.Offered().Single(operation => operation.Id == "getSpace");

        var refused = document.ReadAnswer(getSpace, 200, "{\"id\":\"" + Id + "\",\"x\":1}");

        Assert.Contains("answer.title is missing", refused);
        Assert.Contains("answer.x is no member it takes", refused);
    }

    [Fact]
    public void TheReaderRefusesASchemaKeywordItDoesNotRead()
    {
        var refused = Contract.Load().Check(Contract.Parsed("{\"multipleOf\":2}"), Contract.Parsed("4"), "value");

        Assert.Equal(new[] { "value: the contract reads no multipleOf, which its schema gives" }, refused);
    }

    private static List<string> Sorted(IEnumerable<string> names) =>
        names.OrderBy(name => name, StringComparer.Ordinal).ToList();

    // The SDK writes a time with its offset as +00:00, so each time written is held to the example's
    // at its place as an instant, and the example's own string takes its place.
    private static JToken AsInstants(JToken written, JToken example)
    {
        if (written is JObject members)
        {
            foreach (var member in members.Properties().ToList())
            {
                member.Value = AsInstants(member.Value, example?[member.Name]);
            }
        }
        else if (written is JArray items)
        {
            for (var index = 0; index < items.Count; index++)
            {
                items[index] = AsInstants(items[index], (example as JArray)?[index]);
            }
        }
        else if (written.Type == JTokenType.String && Regex.IsMatch((string)written, @"\A\d{4}-\d{2}-\d{2}T"))
        {
            Assert.Equal(
                DateTimeOffset.Parse((string)written, CultureInfo.InvariantCulture),
                DateTimeOffset.Parse((string)example, CultureInfo.InvariantCulture));
            return example.DeepClone();
        }
        return written;
    }
}
