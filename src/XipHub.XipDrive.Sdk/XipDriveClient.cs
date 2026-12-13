using System;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using XipHub.XipDrive.Sdk.Api;
using XipHub.XipDrive.Sdk.Client;
// The generated settings' type, whose name the class's own property takes inside it.
using ClientSettings = XipHub.XipDrive.Sdk.Client.Configuration;

namespace XipHub.XipDrive.Sdk
{
    /// <summary>
    /// Calls XipDrive's API. Each request to the API carries the key as <c>Authorization</c>, and
    /// <c>Xip-Version</c> with the version of the document. A call that makes something takes the
    /// caller's <c>Idempotency-Key</c>; the client makes up none.
    /// </summary>
    /// <example>
    /// <code>var client = new XipDriveClient(Environment.GetEnvironmentVariable("XIPDRIVE_API_KEY"));</code>
    /// </example>
    public sealed class XipDriveClient : XipDriveApi, IDisposable
    {
        private const string Unread = "The answer could not be read.";

        private readonly HttpClient sending;

        /// <summary>Makes a client from your API key.</summary>
        /// <param name="apiKey">Your API key.</param>
        /// <param name="baseUrl">
        /// Where the API answers: https://api.xipdrive.com unless you name another. Your key is sent
        /// to that address alone, over https, or over http on localhost.
        /// </param>
        /// <param name="timeout">How long a call waits for its answer: 90 seconds unless you say.</param>
        /// <param name="configure">
        /// Sets your proxy or certificates on the handler that sends each call. No redirect is
        /// followed.
        /// </param>
        /// <exception cref="ArgumentException">
        /// No key is given, a header can't carry it, or the base URL is not https.
        /// </exception>
        public XipDriveClient(
            string apiKey,
            string baseUrl = null,
            TimeSpan? timeout = null,
            Action<HttpClientHandler> configure = null)
            : this(apiKey, baseUrl, timeout, Sender(configure))
        {
        }

        // The specs' way in, with a stand-in for the network.
        internal XipDriveClient(string apiKey, string baseUrl, TimeSpan? timeout, HttpMessageHandler sender)
            : this(Address(baseUrl ?? Origins.Production), apiKey, timeout ?? DefaultTimeout, sender)
        {
        }

        private XipDriveClient(Uri address, string apiKey, TimeSpan timeout, HttpMessageHandler sender)
            : this(
                Sending(address, apiKey, timeout, sender),
                Settings(address.OriginalString, timeout))
        {
        }

        private XipDriveClient(HttpClient sending, ClientSettings settings)
            : base(sending, settings)
        {
            this.sending = sending;
            ExceptionFactory = Unsuccessful;
        }

        /// <summary>Closes the client's connections. No call can be made after it.</summary>
        // The generated class's own closes only a connection it made itself, and this one is ours.
        public new void Dispose()
        {
            sending.Dispose();
        }

        // The generator's own throws only from 400, so a redirect, which nothing follows, would
        // answer with nothing at all. A download's 302 is its answer, whose address the client reads:
        // no other answer of a download's below 400 is one, and its body, which may hold an address,
        // is in no error. The audit trail's answer is one JSON object a line, so that another page's,
        // answered as a success, isn't handed back as the trail.
        private static Exception Unsuccessful(string method, IApiResponse response)
        {
            var status = (int)response.StatusCode;
            var success = status >= 200 && status < 300;
            if (method == "GetFileContent" && status >= 200 && status < 400)
            {
                return status == 302 && response.Content is string
                    ? null
                    : new ApiException(status, Unread);
            }
            if (method == "ListAuditEvents" && success && !Lines(response.RawContent))
            {
                return new ApiException(status, Unread);
            }
            return success
                ? null
                : new ApiException(
                    status,
                    "Error calling " + method + ": " + response.RawContent,
                    response.RawContent,
                    response.Headers);
        }

        // Whether each line of an answer that isn't blank is a JSON object.
        private static bool Lines(string answer)
        {
            foreach (var line in answer.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                try
                {
                    JObject.Parse(line);
                }
                catch (JsonException)
                {
                    return false;
                }
            }
            return true;
        }

        private static HttpClientHandler Sender(Action<HttpClientHandler> configure)
        {
            var handler = new HttpClientHandler();
            configure?.Invoke(handler);
            handler.AllowAutoRedirect = false;
            return handler;
        }

        // Where a client calls, one slash at its end gone: https, or http on this machine, by its
        // name or a loopback address written out, so that no name is looked up.
        private static Uri Address(string baseUrl)
        {
            const string refused = "xipdrive: the base URL is not https";
            var given = baseUrl.EndsWith("/", StringComparison.Ordinal)
                ? baseUrl.Substring(0, baseUrl.Length - 1)
                : baseUrl;
            if (!Uri.TryCreate(given, UriKind.Absolute, out var address) || string.IsNullOrEmpty(address.Host))
            {
                throw new ArgumentException(refused);
            }
            var local = address.Host == "localhost"
                || address.Host == "[::1]"
                || Regex.IsMatch(address.Host, @"\A127(\.[0-9]{1,3}){3}\z");
            if (address.Scheme != Uri.UriSchemeHttps && !(local && address.Scheme == Uri.UriSchemeHttp))
            {
                throw new ArgumentException(refused);
            }
            return address;
        }

        private static HttpClient Sending(Uri address, string apiKey, TimeSpan timeout, HttpMessageHandler sender)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new ArgumentException("xipdrive: no API key");
            }
            // A key is printable ASCII with no space, whole. .NET's own refusal of a header would
            // quote the value, the key with it.
            if (apiKey.Any(character => character < '!' || character > '~'))
            {
                throw new ArgumentException(
                    "xipdrive: the API key holds a space, a line break or a non-ASCII character");
            }
            return new HttpClient(new Signer(address.GetLeftPart(UriPartial.Authority), apiKey, sender))
            {
                Timeout = timeout,
            };
        }

        private static ClientSettings Settings(string basePath, TimeSpan timeout)
        {
            var settings = new ClientSettings
            {
                BasePath = basePath,
                Timeout = timeout,
                UserAgent = "xipdrive-dotnet/" + ClientSettings.Version,
            };
            settings.DefaultHeaders["Xip-Version"] = ApiVersion.Value;
            return settings;
        }

        internal static TimeSpan DefaultTimeout => TimeSpan.FromSeconds(90);
    }
}
