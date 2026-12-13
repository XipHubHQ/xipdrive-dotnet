using System;
using System.Threading.Tasks;
using XipHub.XipDrive.Sdk;
using XipHub.XipDrive.Sdk.Model;

namespace XipHub.XipDrive.Examples
{
    internal static class Quickstart
    {
        // Says each item of the folder, oldest first, a page at a time, and answers how many it
        // said. It only reads. The API's refusal stops it, thrown as its ApiException.
        internal static async Task<int> ListAsync(XipDriveClient client, string folderId, Action<string> say)
        {
            var said = 0;
            string cursor = null;
            Items page;
            do
            {
                page = await client.ListFolderItemsAsync(folderId, startingAfter: cursor);
                foreach (var item in page.Data)
                {
                    say(item.Type + "\t" + item.Id + "\t" + item.Name);
                    said++;
                }
                cursor = page.NextCursor;
            }
            while (page.HasMore && cursor != null);
            return said;
        }
    }
}
