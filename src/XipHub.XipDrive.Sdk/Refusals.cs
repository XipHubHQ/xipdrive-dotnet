using System;
using Newtonsoft.Json;
using XipHub.XipDrive.Sdk.Client;
using XipHub.XipDrive.Sdk.Model;

namespace XipHub.XipDrive.Sdk
{
    /// <summary>What the API said when it refused a call.</summary>
    public static class Refusals
    {
        // What a call is thrown as where its answer can't be read.
        internal const string Unread = "The answer could not be read.";

        /// <summary>
        /// Reads what the API said when it refused a call: its code and details, or null where the
        /// error is not a refusal of the API's.
        /// </summary>
        /// <param name="thrown">What a call threw.</param>
        public static ApiErrorObject Refusal(this ApiException thrown)
        {
            return thrown.ErrorContent is string body ? Read(body) : null;
        }

        // What an answer that wasn't a success is thrown as. An error keeps a refusal of the API's
        // and nothing of any other answer, which may hold an address or a key, whoever sent it, and
        // no message quotes a body.
        internal static ApiException Thrown(string method, IApiResponse response)
        {
            var status = (int)response.StatusCode;
            return Read(response.RawContent) == null
                ? new ApiException(status, Unread)
                : new ApiException(
                    status, "Error calling " + method + ": " + status, response.RawContent, response.Headers);
        }

        // The refusal a body holds, by the model of the document's schema of one, or null.
        private static ApiErrorObject Read(string body)
        {
            try
            {
                return JsonConvert.DeserializeObject<ApiError>(body)?.Error;
            }
            catch (Exception)
            {
                // Nothing of what failed is kept: it may quote the answer. A body of another shape,
                // or one without a member the model can't be without, is no refusal.
                return null;
            }
        }
    }
}
