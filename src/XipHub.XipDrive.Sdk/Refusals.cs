using System;
using Newtonsoft.Json;
using XipHub.XipDrive.Sdk.Client;
using XipHub.XipDrive.Sdk.Model;

namespace XipHub.XipDrive.Sdk
{
    /// <summary>What the API said when it refused a call.</summary>
    public static class Refusals
    {
        /// <summary>
        /// Reads what the API said when it refused a call: its code and details, or null where the
        /// error is not a refusal of the API's.
        /// </summary>
        /// <param name="thrown">What a call threw.</param>
        public static ApiErrorObject Refusal(this ApiException thrown)
        {
            if (!(thrown.ErrorContent is string body))
            {
                return null;
            }
            try
            {
                return JsonConvert.DeserializeObject<ApiError>(body)?.Error;
            }
            // A body of another shape fails as JSON, or as a member the model can't be without.
            catch (Exception unread) when (unread is JsonException || unread is ArgumentException)
            {
                return null;
            }
        }
    }
}
