#!/bin/sh
# Makes the SDK from openapi.json, the API's document: scripts/sdk-document.jq writes the document
# it is generated from, openapi-generator 7.17.0 generates the client from that with
# openapi-generator.yaml and templates/, and this script has a download answer the address its 302
# names, sends a completed upload's doc_type_id only when it's set, has a file's type named by the
# caller, leaves an untyped time the string it came as, keeps a signed upload address out of what a
# model prints, keeps the reader's own error out of what a call throws, writes the comments'
# characters back, and writes ApiVersion.cs from the document's info.version and server. Nothing it
# writes is edited by hand. XipDriveClient.cs, Signer.cs and Refusals.cs are the SDK's own, which it
# leaves as they are. The generator is openapi-generator-cli on the PATH or, where
# OPENAPI_GENERATOR_JAR names one, that jar run by java. Nothing is fetched.
set -eu
cd "$(dirname "$0")/.."

sources=src/XipHub.XipDrive.Sdk

generator() {
  if [ -n "${OPENAPI_GENERATOR_JAR:-}" ]; then
    java -jar "$OPENAPI_GENERATOR_JAR" "$@"
  else
    openapi-generator-cli "$@"
  fi
}

found=$(generator version)
if [ "$found" != "7.17.0" ]; then
  echo "scripts/generate.sh takes openapi-generator 7.17.0, and this run has $found." >&2
  exit 1
fi

if ! version=$(jq -er '.info.version | select(test("^[0-9]{4}-[0-9]{2}-[0-9]{2}$"))' openapi.json); then
  echo "openapi.json's info.version is not a day, as 2026-12-06 is." >&2
  exit 1
fi
if ! origin=$(jq -er '.servers | select(length == 1) | .[0].url | select(test("^https://[a-z0-9.-]+$"))' openapi.json); then
  echo "openapi.json's servers aren't one, an https address alone." >&2
  exit 1
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
jq -f scripts/sdk-document.jq openapi.json > "$work/openapi.json"

# The C# files the last run wrote go first, so that one the document no longer makes doesn't stay.
if [ -f .openapi-generator/FILES ]; then
  grep -E '^src/XipHub\.XipDrive\.Sdk/[A-Za-z]+/[A-Za-z0-9_]+\.cs$' .openapi-generator/FILES |
    while IFS= read -r file; do
      rm -f "./$file"
    done
fi

generator generate -g csharp -i "$work/openapi.json" -o . -c openapi-generator.yaml

# Writes a generated file with the lines it holds, given whole, replaced once by others. A generator
# that writes them another way, or more than once, stops here.
replace() {
  if ! GENERATED=$2 OWN=$3 awk '
      BEGIN { lines = split(ENVIRON["GENERATED"], want, "\n") }
      !at && $0 == want[1] {
        if (lines == 1) { print ENVIRON["OWN"]; replaced++ } else { at = 1 }
        next
      }
      at {
        if ($0 != want[++at]) exit 1
        if (at == lines) { print ENVIRON["OWN"]; replaced++; at = 0 }
        next
      }
      { print }
      END { exit replaced != 1 }
    ' "$1" > "$work/replaced"; then
    echo "openapi-generator wrote $1 another way: see how to $4." >&2
    exit 1
  fi
  cat "$work/replaced" > "$1"
}

# A download's 302 is its answer: its data is the signed address in Location, as it was sent, and
# XipDriveClient takes no other answer of a download's.
replace "$sources/Client/ApiClient.cs" \
'                if (!response.IsSuccessStatusCode)
                {
                    return await ToApiResponse<T>(response, default, req.RequestUri).ConfigureAwait(false);
                }' \
'                if (!response.IsSuccessStatusCode)
                {
                    object address = default(T);
                    if ((int)response.StatusCode == 302 && typeof(T) == typeof(string))
                    {
                        address = response.Headers.Location?.OriginalString;
                    }
                    return await ToApiResponse<T>(response, address, req.RequestUri).ConfigureAwait(false);
                }' \
  "answer a download's address"

# The generator reads a successful answer that is empty or null as nothing at all, and for one it
# can't read throws the JSON library's words, which may quote the answer, under status 500. Each is
# one error instead, with the answer's status and nothing of the answer.
replace "$sources/Client/ApiClient.cs" \
'            // at this point, it must be a model (json)
            try
            {
                return JsonConvert.DeserializeObject(await response.Content.ReadAsStringAsync().ConfigureAwait(false), type, _serializerSettings);
            }
            catch (Exception e)
            {
                throw new ApiException(500, e.Message);
            }' \
'            // at this point, it must be a model (json)
            object answer = null;
            try
            {
                answer = JsonConvert.DeserializeObject(await response.Content.ReadAsStringAsync().ConfigureAwait(false), type, _serializerSettings);
            }
            catch (Exception)
            {
                // Nothing of what failed is kept: it may quote the answer.
            }
            return answer ?? throw new ApiException((int)response.StatusCode, "The answer could not be read.");' \
  "hold an unreadable answer to one error"

# A string that looks like a time stays a string where a member takes any value, such as an event's
# data or a keyword's value. A member that is a time is still read as one.
replace "$sources/Client/ApiClient.cs" \
'        public JsonSerializerSettings SerializerSettings { get; set; } = new JsonSerializerSettings
        {' \
'        public JsonSerializerSettings SerializerSettings { get; set; } = new JsonSerializerSettings
        {
            DateParseHandling = DateParseHandling.None,' \
  "leave an untyped time as the string it came as"

# .NET writes a header's value as it stands, so a line break in one would start a second request,
# the API key with it: a value that isn't printable ASCII is refused before anything is sent.
replace "$sources/Client/ApiClient.cs" \
'            if (configuration.UserAgent != null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", configuration.UserAgent);
            }

            if (configuration.DefaultHeaders != null)
            {
                foreach (var headerParam in configuration.DefaultHeaders)
                {
                    request.Headers.Add(headerParam.Key, headerParam.Value);
                }
            }

            if (options.HeaderParameters != null)
            {
                foreach (var headerParam in options.HeaderParameters)
                {
                    foreach (var value in headerParam.Value)
                    {
                        // Todo make content headers actually content headers
                        request.Headers.TryAddWithoutValidation(headerParam.Key, value);
                    }
                }
            }' \
'            // .NET writes a header value as it stands, so a line break in one would start a second
            // request, your API key with it: a value that is not printable ASCII (0x20 to 0x7E) is
            // refused before anything is sent, and never quoted.
            string Carried(string name, string value)
            {
                if (value != null && value.Any(character => character < 0x20 || character > 0x7E))
                {
                    throw new ArgumentException($"xipdrive: the {name} header holds a line break or a non-ASCII character");
                }
                return value;
            }

            if (configuration.UserAgent != null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", Carried("User-Agent", configuration.UserAgent));
            }

            if (configuration.DefaultHeaders != null)
            {
                foreach (var headerParam in configuration.DefaultHeaders)
                {
                    request.Headers.Add(headerParam.Key, Carried(headerParam.Key, headerParam.Value));
                }
            }

            if (options.HeaderParameters != null)
            {
                foreach (var headerParam in options.HeaderParameters)
                {
                    foreach (var value in headerParam.Value)
                    {
                        request.Headers.TryAddWithoutValidation(headerParam.Key, Carried(headerParam.Key, value));
                    }
                }
            }' \
  "refuse a header value a request can't carry"

# A file upload is completed with a doc_type_id of null to make the file of no type, and without one
# to take its folder's: the member is sent only once it's set.
upload=$sources/Model/CompleteFileUpload.cs
replace "$upload" \
'        public string DocTypeId { get; set; }' \
'        public string DocTypeId
        {
            get { return docType; }
            set
            {
                docType = value;
                sendsDocType = true;
            }
        }
        private string docType;
        private bool sendsDocType;

        /// <summary>
        /// Whether DocTypeId is sent: once it is set, to null too.
        /// </summary>
        /// <returns>true once DocTypeId is set</returns>
        public bool ShouldSerializeDocTypeId()
        {
            return sendsDocType;
        }' \
  "send doc_type_id only once it's set"
replace "$upload" \
'            this.DocTypeId = docTypeId;' \
'            if (docTypeId != null)
            {
                this.DocTypeId = docTypeId;
            }' \
  "leave doc_type_id unset where it isn't given"

# A file's type is set to doc_type_id, and null takes it off: the constructor takes it as an argument
# a caller always gives, so that values set alone can't take a type off unsaid.
replace "$sources/Model/SetType.cs" \
'        public SetType(string docTypeId = default, List<SetTypeValuesInner> values = default, bool confirmEndsNow = default)' \
'        public SetType(string docTypeId, List<SetTypeValuesInner> values = default, bool confirmEndsNow = default)' \
  "keep doc_type_id an argument a caller gives"

# An error keeps a refusal of the API's and nothing of any other answer: the generator's own factory
# throws what Refusals gives, where it quoted the whole answer.
replace "$sources/Client/Configuration.cs" \
'                return new ApiException(status,
                    string.Format("Error calling {0}: {1}", methodName, response.RawContent),
                    response.RawContent, response.Headers);' \
'                return Refusals.Thrown(methodName, response);' \
  "keep a refusal and nothing of any other answer"

# A part's upload address is its own credential: printing a part writes it as *, and JSON keeps it
# whole.
for part in UploadPartsInner UploadPartUrlsPartsInner; do
  replace "$sources/Model/$part.cs" \
'            sb.Append("  Url: ").Append(Url).Append("\n");' \
'            sb.Append("  Url: ").Append(Url == null ? null : "*").Append("\n");' \
    "keep a part's address from being printed"
done

# The generator writes a comment's characters, and the package's description, as entities. XML needs
# three of them inside /// comments, which stay; the rest are written back. Its own notes of work to
# do are left out.
grep -E '^src/.*\.cs(proj)?$' .openapi-generator/FILES > "$work/files"
while IFS= read -r file; do
  case $file in
    *.csproj) whole=1 ;;
    *) whole=0 ;;
  esac
  awk -v whole="$whole" '
    /^[ \t]*\/\/ (TODO|Todo)[: ]/ { next }
    /^[ \t]*\/[*]/ { inside = 1 }
    whole == 1 || inside || /^[ \t]*\/\// {
      gsub(/&#39;/, "\047")
      gsub(/&quot;/, "\"")
      gsub(/&#x60;/, "`")
      gsub(/&#x3D;/, "=")
    }
    /[*]\// { inside = 0 }
    { print }
  ' "$file" > "$work/entities"
  cat "$work/entities" > "$file"
done < "$work/files"

# The generator's reader for a two-shape answer puts the whole answer in what it throws, and no call
# has one.
if grep -n -E ': AbstractOpenAPISchema' "$sources"/Model/*.cs; then
  echo "openapi-generator wrote a two-shape answer: see how to read it." >&2
  exit 1
fi
# Nothing the SDK holds writes to a log, and no entity reaches a reader.
if grep -r -n -E '(Console|Debug|Trace)[.]Write|TODO|Todo|FIXME' src; then
  echo "openapi-generator wrote a log line or a note of work to do: see how to leave it out." >&2
  exit 1
fi
if grep -r -n -E '&(#[0-9]+|#x[0-9A-Fa-f]+|quot|apos);' src ||
  grep -r -n -E '&(lt|gt|amp);' src | grep -v -E '^[^:]+:[0-9]+:[[:space:]]*///'; then
  echo "openapi-generator wrote an HTML entity a reader would see: see how to write it back." >&2
  exit 1
fi

cat > "$sources/ApiVersion.cs" <<EOF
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
        public const string Value = "$version";
    }

    // Where XipDrive's API answers.
    internal static class Origins
    {
        internal const string Production = "$origin";
    }
}
EOF
