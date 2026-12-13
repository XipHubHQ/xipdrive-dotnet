using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Xunit;
using XipHub.XipDrive.Examples;
using XipHub.XipDrive.Sdk.Client;

namespace XipHub.XipDrive.Sdk.Tests;

// The quickstart's steps, as examples/Quickstart runs them.
public class QuickstartSpecs
{
    private const string Folder = "01JCB5K2M3N4P5Q6R7S8T9V0W1";

    // A page of the document's example of a folder's items, its one item named as given.
    private static string Page(string name, string cursor)
    {
        var page = (JObject)Contract.Parsed(Contract.Load().Example("listFolderItems"));
        var item = (JObject)page["data"][0].DeepClone();
        item["name"] = name;
        page["data"] = new JArray(item);
        page["has_more"] = cursor != null;
        page["next_cursor"] = cursor;
        return page.ToString();
    }

    [Fact]
    public async Task ItSaysEachItemAPageAtATimeAndOnlyReads()
    {
        var standIn = new StandIn(
            new Answer(200, Page("first.txt", "next")), new Answer(200, Page("second.txt", null)));
        var said = new List<string>();

        var count = await Quickstart.ListAsync(standIn.Client(), Folder, said.Add);

        Assert.Equal(2, count);
        Assert.Equal(new[] { "first.txt", "second.txt" }, said.Select(line => line.Split('\t')[2]));
        Assert.All(standIn.Requests, sent => Assert.Equal("GET", sent.Method));
        Assert.EndsWith("starting_after=next", standIn.Requests[1].Address.Query);
    }

    [Fact]
    public async Task ARefusalStopsIt()
    {
        var standIn = new StandIn(
            403, "{\"error\":{\"code\":\"forbidden\",\"details\":[],\"request_id\":\"" + Folder
                + "\",\"doc_url\":\"https://developer.xipdrive.com/docs/api/\"}}");
        var said = new List<string>();

        var stopped = await Assert.ThrowsAsync<ApiException>(
            () => Quickstart.ListAsync(standIn.Client(), Folder, said.Add));

        Assert.Equal("forbidden", stopped.Refusal().Code);
        Assert.Empty(said);
        Assert.Single(standIn.Requests);
    }
}
