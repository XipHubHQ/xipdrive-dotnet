using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace XipHub.XipDrive.Sdk.Tests;

// Reads what the SDK sends and is answered against the API's document, openapi.json, as the
// repository holds it: the operation a request is, and each thing in it the document refuses, from
// its address, its key and its version to each parameter and its body; and what in an answer or an
// event's body the document's schema refuses. It reads the schema keywords the document uses, and
// refuses a schema with one it doesn't read, so that a document that comes to say more than this
// reads fails the specs rather than passing unread.
internal sealed class Contract
{
    private static readonly Regex Bearer = new Regex(@"\ABearer \S+\z");
    private static readonly Regex PathParameter = new Regex(@"\{([^}]+)\}");
    private static readonly string[] Annotations = { "description", "title", "default", "examples", "format" };
    private static readonly string[] Methods =
        { "get", "put", "post", "delete", "options", "head", "patch", "trace" };
    private static readonly Lazy<Contract> Loaded = new Lazy<Contract>(
        () => new Contract(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openapi.json"))));

    private readonly JObject raw;
    private readonly Uri server;

    private Contract(string document)
    {
        raw = (JObject)Parsed(document);
        Version = (string)raw["info"]["version"];
        server = new Uri((string)raw["servers"][0]["url"]);
        foreach (var route in Names(raw["paths"]))
        {
            var item = (JObject)raw["paths"][route];
            foreach (var method in Methods.Where(item.ContainsKey))
            {
                Operations.Add(Read(route, method, item, (JObject)item[method]));
            }
        }
        foreach (var name in Names(raw["webhooks"]))
        {
            var post = (JObject)raw["webhooks"][name]["post"];
            Webhooks[name] = BodySchema(post);
            WebhookExamples[name] = ExampleOf(post["requestBody"]);
        }
    }

    public static Contract Load() => Loaded.Value;

    /// <summary>The document's info.version, the version of the API it is.</summary>
    public string Version { get; }

    /// <summary>The document's operations, by their paths in order and the method within each.</summary>
    public List<Operation> Operations { get; } = new List<Operation>();

    /// <summary>The schema of the body each event posts, by the event's name.</summary>
    public SortedDictionary<string, JToken> Webhooks { get; } =
        new SortedDictionary<string, JToken>(StringComparer.Ordinal);

    /// <summary>The example of each of those bodies, by the event's name.</summary>
    public SortedDictionary<string, string> WebhookExamples { get; } =
        new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The operations the SDK offers: each one a team's API key can call, by the document's
    /// security, but those of the pinning standard at /pins, which its own clients speak.
    /// </summary>
    public IEnumerable<Operation> Offered() =>
        Operations.Where(operation => operation.TakesKey
            && operation.Path != "/pins"
            && !operation.Path.StartsWith("/pins/", StringComparison.Ordinal));

    /// <summary>The example the document gives of an operation's answer.</summary>
    public string Example(string operationId) =>
        Operations.Single(operation => operation.Id == operationId).Example;

    /// <summary>The value a text holds as JSON, its strings as they are: null where it holds none.</summary>
    public static JToken Parsed(string text)
    {
        try
        {
            using var reader = new JsonTextReader(new StringReader(text))
            {
                DateParseHandling = DateParseHandling.None,
                FloatParseHandling = FloatParseHandling.Decimal,
            };
            if (!reader.Read())
            {
                return null;
            }
            var value = JToken.ReadFrom(reader);
            return reader.Read() ? null : value;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a request against the document, version the version its Xip-Version must name. No
    /// refusal where it fits.
    /// </summary>
    public (string Id, List<string> Refused) ReadRequest(Sent sent, string version)
    {
        var values = new Dictionary<string, string>();
        var operation = Find(sent, values);
        var refused = new List<string>();
        if (operation == null)
        {
            refused.Add(sent.Method + " " + sent.Address + " is no operation of the document");
            return ("", refused);
        }
        var keys = sent.Values("Authorization");
        if (keys.Length != 1 || !Bearer.IsMatch(keys[0]))
        {
            refused.Add("Authorization is not one bearer key");
        }
        if (!sent.Values("Xip-Version").SequenceEqual(new[] { version }))
        {
            refused.Add("Xip-Version is not " + version);
        }

        var query = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var pair in sent.Address.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var sides = pair.Split('=', 2);
            var name = Uri.UnescapeDataString(sides[0]);
            if (!query.TryGetValue(name, out var given))
            {
                query[name] = given = new List<string>();
            }
            given.Add(sides.Length > 1 ? Uri.UnescapeDataString(sides[1]) : "");
        }
        var takesQuery = new HashSet<string>();
        foreach (var parameter in operation.Parameters)
        {
            var name = (string)parameter["name"];
            var place = (string)parameter["in"];
            var given = Array.Empty<string>();
            if (place == "query")
            {
                takesQuery.Add(name);
                given = query.TryGetValue(name, out var queried) ? queried.ToArray() : given;
            }
            else if (place == "header")
            {
                given = sent.Values(name);
            }
            else if (place == "path" && values.TryGetValue(name, out var segment))
            {
                given = new[] { segment };
            }
            var at = place + " " + name;
            if (given.Length == 0)
            {
                if ((bool?)parameter["required"] == true)
                {
                    refused.Add(at + " is missing");
                }
            }
            else if (given.Length > 1)
            {
                refused.Add(at + " is sent " + given.Length + " times");
            }
            else
            {
                refused.AddRange(CheckText(parameter["schema"], given[0], at));
            }
        }
        foreach (var name in query.Keys.Where(name => !takesQuery.Contains(name)))
        {
            refused.Add("query " + name + " is no parameter of " + operation.Id);
        }

        if (operation.Body != null)
        {
            var type = sent.Values("Content-Type").FirstOrDefault() ?? "";
            if (!type.StartsWith("application/json", StringComparison.Ordinal))
            {
                refused.Add("the body is not sent as JSON");
            }
            var value = Parsed(sent.Body);
            if (value == null)
            {
                refused.Add("the body is no JSON");
            }
            else
            {
                refused.AddRange(Check(operation.Body, value, "body"));
            }
        }
        else if (sent.Body.Length > 0)
        {
            refused.Add("a body the operation takes none of");
        }
        return (operation.Id, refused);
    }

    /// <summary>
    /// Reads an answer against the document: what in it the operation's answer for its status
    /// refuses. An empty body is an answer that carries none.
    /// </summary>
    public List<string> ReadAnswer(Operation operation, int status, string body)
    {
        var answer = operation.Responses[status.ToString(CultureInfo.InvariantCulture)];
        if (answer == null)
        {
            return new List<string> { operation.Id + " gives no " + status };
        }
        var content = (JObject)Resolve(answer)["content"];
        if (content == null)
        {
            return body.Length == 0
                ? new List<string>()
                : new List<string> { operation.Id + " carries no body" };
        }
        var refused = new List<string>();
        if (content.ContainsKey("application/x-ndjson"))
        {
            var schema = content["application/x-ndjson"]["schema"];
            var number = 0;
            foreach (var line in body.TrimEnd('\n').Split('\n'))
            {
                number++;
                var read = Parsed(line);
                if (read == null)
                {
                    refused.Add("line " + number + " is no JSON");
                }
                else
                {
                    refused.AddRange(Check(schema, read, "line " + number));
                }
            }
            return refused;
        }
        var value = Parsed(body);
        return value == null
            ? new List<string> { operation.Id + "'s answer is no JSON" }
            : Check(content["application/json"]?["schema"], value, "answer");
    }

    /// <summary>What the operation's Xip-Version parameter refuses in version.</summary>
    public List<string> VersionRefused(Operation operation, string version)
    {
        var parameter = operation.Parameters.SingleOrDefault(
            each => (string)each["in"] == "header" && (string)each["name"] == "Xip-Version");
        return parameter == null
            ? new List<string> { operation.Id + " takes no Xip-Version" }
            : CheckText(parameter["schema"], version, "header Xip-Version");
    }

    /// <summary>What the schema refuses in value, each at its place from at; none where it fits.</summary>
    public List<string> Check(JToken schema, JToken value, string at)
    {
        var refused = new List<string>();
        var shape = (JObject)schema;
        foreach (var keyword in Names(shape))
        {
            var rule = shape[keyword];
            switch (keyword)
            {
                case "$ref":
                    refused.AddRange(Check(Pointer((string)rule), value, at));
                    break;
                case "type":
                    var names = rule is JArray list ? list.Select(name => (string)name) : new[] { (string)rule };
                    if (!names.Any(name => IsType(name, value)))
                    {
                        refused.Add(at + " is not of the type " + Written(rule));
                    }
                    break;
                case "enum":
                    if (!rule.Any(allowed => JToken.DeepEquals(allowed, value)))
                    {
                        refused.Add(at + " is " + Written(value) + ", none of " + Written(rule));
                    }
                    break;
                case "const":
                    if (!JToken.DeepEquals(rule, value))
                    {
                        refused.Add(at + " is " + Written(value) + ", not " + Written(rule));
                    }
                    break;
                case "minLength":
                case "maxLength":
                    if (value.Type == JTokenType.String)
                    {
                        var length = ((string)value).EnumerateRunes().Count();
                        if (keyword == "minLength" ? length < (int)rule : length > (int)rule)
                        {
                            refused.Add(at + " is past its " + keyword + " of " + Written(rule));
                        }
                    }
                    break;
                case "pattern":
                    if (value.Type == JTokenType.String && !Regex.IsMatch((string)value, (string)rule))
                    {
                        refused.Add(at + " is not of the pattern " + Written(rule));
                    }
                    break;
                case "minimum":
                case "maximum":
                case "exclusiveMinimum":
                    if (value.Type == JTokenType.Integer || value.Type == JTokenType.Float)
                    {
                        var number = (decimal)value;
                        var bound = (decimal)rule;
                        if (keyword == "minimum" && number < bound
                            || keyword == "maximum" && number > bound
                            || keyword == "exclusiveMinimum" && number <= bound)
                        {
                            refused.Add(at + " is past its " + keyword + " of " + Written(rule));
                        }
                    }
                    break;
                case "minItems":
                case "maxItems":
                    if (value is JArray counted
                        && (keyword == "minItems" ? counted.Count < (int)rule : counted.Count > (int)rule))
                    {
                        refused.Add(at + " is past its " + keyword + " of " + Written(rule));
                    }
                    break;
                case "items":
                    if (value is JArray items)
                    {
                        for (var index = 0; index < items.Count; index++)
                        {
                            refused.AddRange(Check(rule, items[index], at + "[" + index + "]"));
                        }
                    }
                    break;
                case "properties":
                    if (value is JObject held)
                    {
                        foreach (var name in Names(rule).Where(held.ContainsKey))
                        {
                            refused.AddRange(Check(rule[name], held[name], at + "." + name));
                        }
                    }
                    break;
                case "required":
                    if (value is JObject members)
                    {
                        foreach (var name in rule.Select(name => (string)name))
                        {
                            if (!members.ContainsKey(name))
                            {
                                refused.Add(at + "." + name + " is missing");
                            }
                        }
                    }
                    break;
                case "additionalProperties":
                    if (value is JObject others)
                    {
                        var listed = shape["properties"] as JObject;
                        foreach (var name in Names(others).Where(name => listed?.ContainsKey(name) != true))
                        {
                            if (rule is JObject)
                            {
                                refused.AddRange(Check(rule, others[name], at + "." + name));
                            }
                            else if (!(bool)rule)
                            {
                                refused.Add(at + "." + name + " is no member it takes");
                            }
                        }
                    }
                    break;
                case "propertyNames":
                    if (value is JObject named)
                    {
                        foreach (var name in Names(named))
                        {
                            refused.AddRange(Check(rule, new JValue(name), at + " name " + name));
                        }
                    }
                    break;
                case "anyOf":
                case "oneOf":
                    var fits = rule.Count(member => Check(member, value, at).Count == 0);
                    if (keyword == "anyOf" ? fits == 0 : fits != 1)
                    {
                        refused.Add(at + " fits " + fits + " of its " + keyword);
                    }
                    break;
                default:
                    if (!Annotations.Contains(keyword))
                    {
                        refused.Add(at + ": the contract reads no " + keyword + ", which its schema gives");
                    }
                    break;
            }
        }
        return refused;
    }

    // A parameter's text, read as its schema's type, against the schema.
    private List<string> CheckText(JToken schema, string text, string at)
    {
        var type = Resolve(schema)["type"];
        if (type?.Type == JTokenType.String && (string)type == "integer")
        {
            return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                ? Check(schema, new JValue(number), at)
                : new List<string> { at + " is " + text + ", no integer" };
        }
        return Check(schema, new JValue(text), at);
    }

    private static bool IsType(string name, JToken value)
    {
        switch (name)
        {
            case "null":
                return value.Type == JTokenType.Null;
            case "boolean":
                return value.Type == JTokenType.Boolean;
            case "string":
                return value.Type == JTokenType.String;
            case "number":
                return value.Type == JTokenType.Integer || value.Type == JTokenType.Float;
            case "integer":
                return value.Type == JTokenType.Integer
                    || value.Type == JTokenType.Float && (decimal)value == Math.Truncate((decimal)value);
            case "array":
                return value.Type == JTokenType.Array;
            case "object":
                return value.Type == JTokenType.Object;
            default:
                return false;
        }
    }

    private Operation Read(string route, string method, JObject item, JObject entry)
    {
        var operation = new Operation
        {
            Method = method.ToUpperInvariant(),
            Path = route,
            Id = (string)entry["operationId"],
        };
        var security = (JArray)(entry["security"] ?? raw["security"]) ?? new JArray();
        operation.TakesKey = security.Count == 1 && ((JObject)security[0]).ContainsKey("apiKey");
        foreach (var owner in new[] { item, entry })
        {
            foreach (var value in (JArray)owner["parameters"] ?? new JArray())
            {
                operation.Parameters.Add((JObject)Resolve(value));
            }
        }
        if (entry.ContainsKey("requestBody"))
        {
            operation.Body = BodySchema(entry);
            operation.RequestExample = ExampleOf(entry["requestBody"]);
        }
        operation.Responses = (JObject)entry["responses"];
        var success = Names(operation.Responses).First(status => status[0] == '2' || status[0] == '3');
        operation.Success = int.Parse(success, CultureInfo.InvariantCulture);
        operation.Example = ExampleOf(operation.Responses[success]);

        // The path on the document's server, each {name} in it a segment of its own.
        operation.PathNames.AddRange(PathParameter.Matches(route).Select(found => found.Groups[1].Value));
        var parts = PathParameter.Split(server.AbsolutePath.TrimEnd('/') + route)
            .Where((_, index) => index % 2 == 0)
            .Select(Regex.Escape);
        operation.Pattern = new Regex(@"\A" + string.Join("([^/]+)", parts) + @"\z");
        return operation;
    }

    private Operation Find(Sent sent, Dictionary<string, string> values)
    {
        var to = sent.Address;
        if (to.Scheme != server.Scheme || to.Authority != server.Authority)
        {
            return null;
        }
        foreach (var operation in Operations)
        {
            var match = operation.Pattern.Match(to.AbsolutePath);
            if (operation.Method == sent.Method && match.Success)
            {
                for (var index = 0; index < operation.PathNames.Count; index++)
                {
                    values[operation.PathNames[index]] = Uri.UnescapeDataString(match.Groups[index + 1].Value);
                }
                return operation;
            }
        }
        return null;
    }

    // The example an answer or a body gives: a text as it is, any other value as the JSON it writes.
    private string ExampleOf(JToken holder)
    {
        if (!(Resolve(holder)["content"] is JObject content))
        {
            return "";
        }
        foreach (var type in Names(content))
        {
            var example = content[type]["example"];
            if (example != null)
            {
                return example.Type == JTokenType.String ? (string)example : Written(example);
            }
        }
        return "";
    }

    private JToken BodySchema(JObject entry)
    {
        var media = Resolve(entry["requestBody"])["content"]?["application/json"];
        return media?["schema"]
            ?? throw new InvalidOperationException("a body in openapi.json is not JSON");
    }

    // The object a $ref names, if the value holds one, or the value.
    private JToken Resolve(JToken value)
    {
        var found = value;
        while (found is JObject holder && holder.ContainsKey("$ref"))
        {
            found = Pointer((string)holder["$ref"]);
        }
        return found;
    }

    private JToken Pointer(string reference)
    {
        JToken found = reference.StartsWith("#/", StringComparison.Ordinal) ? raw : null;
        foreach (var part in reference.Substring(2).Split('/'))
        {
            found = found?[part.Replace("~1", "/").Replace("~0", "~")];
        }
        return found as JObject
            ?? throw new InvalidOperationException(reference + " names nothing in the document");
    }

    private static string Written(JToken value) => value.ToString(Formatting.None);

    private static IEnumerable<string> Names(JToken holder) =>
        ((JObject)holder).Properties().Select(member => member.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

    /// <summary>One operation of the document.</summary>
    internal sealed class Operation
    {
        public string Id { get; set; }

        public string Method { get; set; }

        public string Path { get; set; }

        /// <summary>The first status of 2xx or 3xx it answers.</summary>
        public int Success { get; set; }

        /// <summary>The body the document gives as that answer's example, empty where it carries none.</summary>
        public string Example { get; set; } = "";

        /// <summary>The example the document gives of the body it takes, empty where it takes none.</summary>
        public string RequestExample { get; set; } = "";

        /// <summary>Whether a team's API key is what it takes.</summary>
        public bool TakesKey { get; set; }

        internal List<JObject> Parameters { get; } = new List<JObject>();

        internal List<string> PathNames { get; } = new List<string>();

        internal JToken Body { get; set; }

        internal JObject Responses { get; set; }

        internal Regex Pattern { get; set; }
    }
}
