// Lists a team folder's folders and files with a key that reaches the folder. It only reads.
//
// Run it from a clone of this repository, with the .NET 10 SDK:
//
//     XIPDRIVE_API_KEY=xd_key_live_… XIPDRIVE_FOLDER_ID=… dotnet run --project examples/Quickstart
using System;
using XipHub.XipDrive.Examples;
using XipHub.XipDrive.Sdk;
using XipHub.XipDrive.Sdk.Client;

try
{
    var client = new XipDriveClient(Environment.GetEnvironmentVariable("XIPDRIVE_API_KEY"));
    await Quickstart.ListAsync(client, Environment.GetEnvironmentVariable("XIPDRIVE_FOLDER_ID"), Console.WriteLine);
    return 0;
}
catch (ApiException refused) when (refused.Refusal() != null)
{
    Console.Error.WriteLine("refused: " + refused.Refusal().Code);
    return 1;
}
catch (Exception stopped)
{
    Console.Error.WriteLine(stopped.Message);
    return 1;
}
