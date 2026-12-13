using System;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace XipHub.XipDrive.Sdk
{
    // Puts the API key on a request to the API's address, and on no other, and takes it off once the
    // request is sent, so that neither a response nor an error the SDK hands back carries it.
    internal sealed class Signer : DelegatingHandler
    {
        // The one place a key is kept. It is no field of a signer, so a tool that dumps a client's
        // fields, the private ones too, finds no key. A C# closure would not do: what it captures
        // is a field anyone can read.
        private static readonly ConditionalWeakTable<Signer, string> Keys =
            new ConditionalWeakTable<Signer, string>();

        private readonly string origin;

        internal Signer(string origin, string apiKey, HttpMessageHandler inner)
            : base(inner)
        {
            this.origin = origin;
            Keys.Add(this, "Bearer " + apiKey);
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!string.Equals(
                    request.RequestUri.GetLeftPart(UriPartial.Authority), origin, StringComparison.Ordinal)
                || !Keys.TryGetValue(this, out string bearer))
            {
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }

            request.Headers.Remove("Authorization");
            request.Headers.TryAddWithoutValidation("Authorization", bearer);
            try
            {
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                request.Headers.Remove("Authorization");
            }
        }
    }
}
