using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace XipHub.XipDrive.Sdk.Tests;

/// <summary>
/// Keeps every credential out of the specs: before any of them runs, anything in the process's
/// environment shaped like a credential, or named for XipDrive, goes. The day a real key sits in a
/// developer's shell, a spec that could reach the API still has nothing to reach it with.
/// </summary>
internal static class Credentials
{
    private static readonly Regex Shape = new Regex(
        @"\AXIPDRIVE_|TOKEN|SECRET|PASSWORD|CREDENTIAL|AUTH|APIKEY|API_KEY|_KEYS?\z|COOKIE|PRIVATE",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool Shaped(string name) => Shape.IsMatch(name);

    /// <summary>The name of each such variable in the process's environment, sorted.</summary>
    public static List<string> Left()
    {
        var left = new List<string>();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name && Shaped(name))
            {
                left.Add(name);
            }
        }
        left.Sort(StringComparer.Ordinal);
        return left;
    }

    // A module's initializer runs before any other code of the module, so before any spec.
    [ModuleInitializer]
    internal static void Strip()
    {
        foreach (var name in Left())
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}

// Only names are read.
public class CredentialSpecs
{
    [Fact]
    public void NoCredentialReachesASpec()
    {
        Assert.Empty(Credentials.Left());
        Assert.True(Credentials.Shaped("XIPDRIVE_API_KEY"));
        Assert.True(Credentials.Shaped("XIPDRIVE_FOLDER_ID"));
        Assert.True(Credentials.Shaped("GITHUB_TOKEN"));
        Assert.False(Credentials.Shaped("PATH"));
    }
}
