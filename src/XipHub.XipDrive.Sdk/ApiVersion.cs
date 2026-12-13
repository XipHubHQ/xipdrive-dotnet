// Written by scripts/generate.sh from openapi.json's info.version and server. Do not edit.

namespace XipHub.XipDrive.Sdk
{
    /// <summary>
    /// The version of XipDrive's API this SDK is generated from, which every request names in its
    /// Xip-Version header.
    /// </summary>
    public static class ApiVersion
    {
        /// <summary>The version, the day the API's document names it by.</summary>
        public const string Value = "2026-09-26";
    }

    // Where XipDrive's API answers.
    internal static class Origins
    {
        internal const string Production = "https://api.xipdrive.com";
    }
}
