using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq.Expressions;
using System.Text;

namespace AI.SmartStandards {

  /// <summary>
  /// URI convention and parameter codecs of MCP resources.
  /// <para>
  /// URIs: 'mcp://resources/&lt;route-namespace&gt;/&lt;resource-name&gt;' plus RFC 6570 form-style query expansion
  /// '{?p1,p2}' in lambda parameter order. The URI is an identifier, never a network destination.
  /// </para>
  /// <para>
  /// Query parsing: by name (order-independent), every parameter is required, duplicate/unknown/missing parameters
  /// and invalid percent escapes are rejected. Values are decoded exactly once (RFC 3986, UTF-8); '+' is a literal plus.
  /// </para>
  /// <para>
  /// Plain codecs (invariant): string, char, bool ('true'/'false'), integral numbers, float/double ('R'), decimal,
  /// Guid ('D'), enums (member name), DateTime / DateTimeOffset (ISO 8601 'o'), DateOnly ('yyyy-MM-dd'),
  /// TimeOnly ('HH:mm:ss.FFFFFFF'), TimeSpan ('c'). All other types (DTOs, arrays, collections, dictionaries):
  /// compact JSON (Newtonsoft, no type name handling, bounded depth).
  /// </para>
  /// <para>
  /// Null convention: nullable value types and non-string reference types use the literal 'null'. Strings use
  /// '~null' for null; a literal leading '~' is escaped as '~~' (all other strings incl. the empty string and the
  /// text 'null' are taken literally).
  /// </para>
  /// </summary>
  internal static class McpResourceUriCodec {

    /// <summary>
    /// Scheme and authority of all resource URIs (canonical lower case).
    /// </summary>
    internal const string UriPrefix = "mcp://resources/";

    /// <summary>
    /// Maximum accepted length of a resource URI (security limit).
    /// </summary>
    internal const int MaxUriLength = 8192;

    /// <summary>
    /// Maximum accepted JSON nesting depth of complex URI parameter values (security limit).
    /// </summary>
    internal const int MaxJsonDepth = 32;

    private const string _StringNullMarker = "~null";

    private static readonly UTF8Encoding _StrictUtf8 = new UTF8Encoding(false, true);

    /// <summary>
    /// Builds the fixed part of the resource URI, e.g. 'mcp://resources/calendar/GetEvents'.
    /// </summary>
    public static string BuildUriBase(string routeNamespace, string resourceName) {

      StringBuilder uri = new StringBuilder(UriPrefix);

      foreach (string segment in routeNamespace.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries)) {
        uri.Append(Uri.EscapeDataString(segment));
        uri.Append('/');
      }

      uri.Append(Uri.EscapeDataString(resourceName));
      return uri.ToString();
    }

    /// <summary>
    /// Builds the RFC 6570 URI template (form-style query expansion), or returns the base URI if there are no
    /// external parameters.
    /// </summary>
    public static string BuildUriTemplate(string uriBase, ParameterExpression[] externalParameters) {

      if (externalParameters.Length == 0) {
        return uriBase;
      }

      List<string> names = new List<string>();
      foreach (ParameterExpression parameter in externalParameters) {
        names.Add(parameter.Name);
      }

      return uriBase + "{?" + string.Join(",", names.ToArray()) + "}";
    }

    /// <summary>
    /// Splits a resource URI into the canonical base (prefix lower case, path unchanged) and the raw query.
    /// Returns false if the URI does not use the resource scheme/authority.
    /// </summary>
    public static bool TrySplitUri(string uri, out string uriBase, out string query) {

      uriBase = null;
      query = null;

      if (string.IsNullOrEmpty(uri) || !uri.StartsWith(UriPrefix, StringComparison.OrdinalIgnoreCase)) {
        return false;
      }

      string path = uri.Substring(UriPrefix.Length);
      string rawQuery = string.Empty;
      int queryIndex = path.IndexOf('?');
      if (queryIndex >= 0) {
        rawQuery = path.Substring(queryIndex + 1);
        path = path.Substring(0, queryIndex);
      }

      uriBase = UriPrefix + path;
      query = rawQuery;
      return true;
    }

    /// <summary>
    /// Parses the raw query into decoded name/value pairs (rejecting duplicates, empty segments and invalid escapes).
    /// </summary>
    public static Dictionary<string, string> ParseQuery(string query) {

      Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
      if (string.IsNullOrEmpty(query)) {
        return result;
      }
      if (query.IndexOf('#') >= 0) {
        throw new McpResourceParameterException("Resource URIs must not contain a fragment.");
      }

      foreach (string pair in query.Split('&')) {

        int separatorIndex = pair.IndexOf('=');
        if (pair.Length == 0 || separatorIndex <= 0) {
          throw new McpResourceParameterException("The resource URI query is malformed (expected 'name=value' pairs separated by '&').");
        }

        string name = PercentDecode(pair.Substring(0, separatorIndex));
        string value = PercentDecode(pair.Substring(separatorIndex + 1));

        if (result.ContainsKey(name)) {
          throw new McpResourceParameterException("The resource URI parameter '" + name + "' is specified more than once.");
        }
        result.Add(name, value);
      }

      return result;
    }

    /// <summary>
    /// Decodes RFC 3986 percent escapes exactly once (UTF-8, strict); '+' stays a literal plus.
    /// </summary>
    public static string PercentDecode(string encoded) {

      List<byte> bytes = new List<byte>();
      StringBuilder literalRun = new StringBuilder();

      try {

        for (int i = 0; i < encoded.Length; i++) {

          char current = encoded[i];
          if (current != '%') {
            literalRun.Append(current);
            continue;
          }

          if (literalRun.Length > 0) {
            bytes.AddRange(_StrictUtf8.GetBytes(literalRun.ToString()));
            literalRun.Clear();
          }

          if (i + 2 >= encoded.Length || !IsHexDigit(encoded[i + 1]) || !IsHexDigit(encoded[i + 2])) {
            throw new McpResourceParameterException("The resource URI contains an invalid percent escape.");
          }
          bytes.Add(byte.Parse(encoded.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
          i += 2;
        }

        if (literalRun.Length > 0) {
          bytes.AddRange(_StrictUtf8.GetBytes(literalRun.ToString()));
        }
        return _StrictUtf8.GetString(bytes.ToArray());
      }
      catch (ArgumentException) {
        //DecoderFallbackException / EncoderFallbackException (invalid UTF-8 or lone surrogates)
        throw new McpResourceParameterException("The resource URI contains an invalid UTF-8 sequence.");
      }
    }

    /// <summary>
    /// Encodes a value for a URI query parameter (inverse of DecodeValue; RFC 3986 percent encoding, UTF-8).
    /// </summary>
    public static string EncodeValue(object value, Type type) {
      return Uri.EscapeDataString(FormatValue(value, type));
    }

    /// <summary>
    /// Formats a value in its (not yet percent encoded) URI text representation (see class documentation).
    /// </summary>
    public static string FormatValue(object value, Type type) {

      if (type == typeof(string)) {
        string text = (string)value;
        if (text == null) {
          return _StringNullMarker;
        }
        if (text.StartsWith("~", StringComparison.Ordinal)) {
          return "~" + text;
        }
        return text;
      }

      if (value == null) {
        return "null";
      }

      Type plainType = Nullable.GetUnderlyingType(type);
      if (plainType == null) {
        plainType = type;
      }

      if (IsPlainType(plainType)) {
        return FormatPlainValue(value, plainType);
      }

      return JsonConvert.SerializeObject(value, Formatting.None, CreateSerializerSettings());
    }

    /// <summary>
    /// Converts the (already percent decoded) URI text of a parameter to the given CLR type.
    /// </summary>
    public static object DecodeValue(string text, Type type, string parameterName) {

      if (type == typeof(string)) {
        if (string.Equals(text, _StringNullMarker, StringComparison.Ordinal)) {
          return null;
        }
        if (text.StartsWith("~~", StringComparison.Ordinal)) {
          return text.Substring(1);
        }
        if (text.StartsWith("~", StringComparison.Ordinal)) {
          throw new McpResourceParameterException(
            "The value of the resource URI parameter '" + parameterName + "' starts with a single '~' (use '~null' for null and '~~' for a literal leading '~')."
          );
        }
        return text;
      }

      Type plainType = Nullable.GetUnderlyingType(type);
      bool isNullable = (plainType != null) || !type.IsValueType;
      if (plainType == null) {
        plainType = type;
      }

      if (IsPlainType(plainType)) {

        if (string.Equals(text, "null", StringComparison.Ordinal)) {
          if (isNullable) {
            return null;
          }
          throw new McpResourceParameterException("The resource URI parameter '" + parameterName + "' must not be null.");
        }

        object plainValue;
        if (!TryParsePlainValue(text, plainType, out plainValue)) {
          throw new McpResourceParameterException("The value of the resource URI parameter '" + parameterName + "' is not a valid " + DescribeType(type) + ".");
        }
        return plainValue;
      }

      object jsonValue = DeserializeJson(text, type, parameterName);
      if (jsonValue == null && type.IsValueType && Nullable.GetUnderlyingType(type) == null) {
        throw new McpResourceParameterException("The resource URI parameter '" + parameterName + "' must not be null.");
      }
      return jsonValue;
    }

    /// <summary>
    /// Parses the reserved '_' parameter (JSON object with string values) into the UJMW side channel dictionary.
    /// </summary>
    public static Dictionary<string, string> DecodeSideChannel(string text) {

      JToken token;
      try {
        using (StringReader stringReader = new StringReader(text)) {
          using (JsonTextReader reader = new JsonTextReader(stringReader)) {
            reader.MaxDepth = MaxJsonDepth;
            reader.DateParseHandling = DateParseHandling.None;
            token = JToken.ReadFrom(reader);
            if (reader.Read()) {
              throw new McpResourceParameterException("The resource URI parameter '_' contains additional content after the JSON object.");
            }
          }
        }
      }
      catch (JsonException) {
        throw new McpResourceParameterException("The resource URI parameter '_' must be a JSON object with string values.");
      }

      JObject sideChannel = token as JObject;
      if (sideChannel == null) {
        throw new McpResourceParameterException("The resource URI parameter '_' must be a JSON object with string values.");
      }

      Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
      foreach (JProperty property in sideChannel.Properties()) {
        if (property.Value.Type == JTokenType.Null) {
          result[property.Name] = null;
        }
        else if (property.Value.Type == JTokenType.String) {
          result[property.Name] = property.Value.Value<string>();
        }
        else {
          throw new McpResourceParameterException("The resource URI parameter '_' must be a JSON object with string values.");
        }
      }

      return result;
    }

    /// <summary>
    /// Creates the serializer settings used for URI values and target request bodies (no type name handling,
    /// bounded depth).
    /// </summary>
    public static JsonSerializerSettings CreateSerializerSettings() {
      JsonSerializerSettings settings = new JsonSerializerSettings();
      settings.TypeNameHandling = TypeNameHandling.None;
      settings.MaxDepth = MaxJsonDepth;
      settings.DateParseHandling = DateParseHandling.None;
      return settings;
    }

    /// <summary>
    /// True for collection/dictionary interfaces which Newtonsoft.Json can deserialize safely into concrete types.
    /// </summary>
    public static bool IsJsonContainerInterface(Type type) {

      if (!type.IsInterface || !type.IsGenericType) {
        return false;
      }

      Type definition = type.GetGenericTypeDefinition();
      return definition == typeof(IEnumerable<>) || definition == typeof(ICollection<>) || definition == typeof(IList<>) ||
        definition == typeof(IReadOnlyCollection<>) || definition == typeof(IReadOnlyList<>) ||
        definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>);
    }

    /// <summary>
    /// Returns a short type label for parameter hints (e.g. 'Int32', 'DateTime (ISO 8601)', 'JSON').
    /// </summary>
    public static string DescribeType(Type type) {

      Type plainType = Nullable.GetUnderlyingType(type);
      string suffix = string.Empty;
      if (plainType != null) {
        suffix = ", nullable";
      }
      else {
        plainType = type;
      }

      if (plainType == typeof(string)) {
        return "String";
      }
      if (plainType.IsEnum) {
        return "enum " + plainType.Name + " (" + string.Join("|", Enum.GetNames(plainType)) + ")" + suffix;
      }
      if (plainType == typeof(DateTime) || plainType == typeof(DateTimeOffset)) {
        return plainType.Name + " (ISO 8601)" + suffix;
      }
      if (plainType == typeof(DateOnly)) {
        return "DateOnly (yyyy-MM-dd)" + suffix;
      }
      if (plainType == typeof(TimeOnly)) {
        return "TimeOnly (HH:mm:ss)" + suffix;
      }
      if (plainType == typeof(TimeSpan)) {
        return "TimeSpan ([-][d.]hh:mm:ss[.fffffff])" + suffix;
      }
      if (IsPlainType(plainType)) {
        return plainType.Name + suffix;
      }
      return "JSON " + plainType.Name;
    }

    private static object DeserializeJson(string text, Type type, string parameterName) {
      try {
        JsonSerializer serializer = JsonSerializer.Create(CreateSerializerSettings());
        using (StringReader stringReader = new StringReader(text)) {
          using (JsonTextReader reader = new JsonTextReader(stringReader)) {
            reader.MaxDepth = MaxJsonDepth;
            reader.DateParseHandling = DateParseHandling.None;
            object value = serializer.Deserialize(reader, type);
            if (reader.Read()) {
              throw new McpResourceParameterException("The value of the resource URI parameter '" + parameterName + "' contains additional content after the JSON value.");
            }
            return value;
          }
        }
      }
      catch (JsonException) {
        throw new McpResourceParameterException("The value of the resource URI parameter '" + parameterName + "' is not valid JSON for " + DescribeType(type) + ".");
      }
      catch (ArgumentException) {
        throw new McpResourceParameterException("The value of the resource URI parameter '" + parameterName + "' is not valid JSON for " + DescribeType(type) + ".");
      }
      catch (FormatException) {
        throw new McpResourceParameterException("The value of the resource URI parameter '" + parameterName + "' is not valid JSON for " + DescribeType(type) + ".");
      }
    }

    private static bool IsPlainType(Type type) {
      return type == typeof(string) || type == typeof(char) || type == typeof(bool) || type.IsEnum ||
        type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
        type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong) ||
        type == typeof(float) || type == typeof(double) || type == typeof(decimal) || type == typeof(Guid) ||
        type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) ||
        type == typeof(TimeOnly) || type == typeof(TimeSpan);
    }

    private static string FormatPlainValue(object value, Type type) {

      if (type == typeof(bool)) {
        if ((bool)value) {
          return "true";
        }
        return "false";
      }
      if (type.IsEnum) {
        return value.ToString();
      }
      if (type == typeof(float)) {
        return ((float)value).ToString("R", CultureInfo.InvariantCulture);
      }
      if (type == typeof(double)) {
        return ((double)value).ToString("R", CultureInfo.InvariantCulture);
      }
      if (type == typeof(Guid)) {
        return ((Guid)value).ToString("D");
      }
      if (type == typeof(DateTime)) {
        return ((DateTime)value).ToString("o", CultureInfo.InvariantCulture);
      }
      if (type == typeof(DateTimeOffset)) {
        return ((DateTimeOffset)value).ToString("o", CultureInfo.InvariantCulture);
      }
      if (type == typeof(DateOnly)) {
        return ((DateOnly)value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
      }
      if (type == typeof(TimeOnly)) {
        return ((TimeOnly)value).ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
      }
      if (type == typeof(TimeSpan)) {
        return ((TimeSpan)value).ToString("c", CultureInfo.InvariantCulture);
      }
      return Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static bool TryParsePlainValue(string text, Type type, out object value) {

      value = null;
      CultureInfo invariant = CultureInfo.InvariantCulture;

      if (type == typeof(char)) {
        if (text.Length != 1) {
          return false;
        }
        value = text[0];
        return true;
      }
      if (type == typeof(bool)) {
        if (string.Equals(text, "true", StringComparison.Ordinal)) {
          value = true;
          return true;
        }
        if (string.Equals(text, "false", StringComparison.Ordinal)) {
          value = false;
          return true;
        }
        return false;
      }
      if (type.IsEnum) {
        return TryParseEnum(text, type, out value);
      }
      if (type == typeof(Guid)) {
        Guid guid;
        if (!Guid.TryParseExact(text, "D", out guid)) {
          return false;
        }
        value = guid;
        return true;
      }
      if (type == typeof(DateTime)) {
        DateTime dateTime;
        if (!DateTime.TryParse(text, invariant, DateTimeStyles.RoundtripKind, out dateTime)) {
          return false;
        }
        value = dateTime;
        return true;
      }
      if (type == typeof(DateTimeOffset)) {
        DateTimeOffset dateTimeOffset;
        if (!DateTimeOffset.TryParse(text, invariant, DateTimeStyles.RoundtripKind, out dateTimeOffset)) {
          return false;
        }
        value = dateTimeOffset;
        return true;
      }
      if (type == typeof(DateOnly)) {
        DateOnly dateOnly;
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", invariant, DateTimeStyles.None, out dateOnly)) {
          return false;
        }
        value = dateOnly;
        return true;
      }
      if (type == typeof(TimeOnly)) {
        TimeOnly timeOnly;
        if (!TimeOnly.TryParse(text, invariant, DateTimeStyles.None, out timeOnly)) {
          return false;
        }
        value = timeOnly;
        return true;
      }
      if (type == typeof(TimeSpan)) {
        TimeSpan timeSpan;
        if (!TimeSpan.TryParseExact(text, "c", invariant, out timeSpan)) {
          return false;
        }
        value = timeSpan;
        return true;
      }

      return TryParseNumber(text, type, out value);
    }

    private static bool TryParseEnum(string text, Type type, out object value) {

      value = null;
      if (text.Length == 0 || char.IsDigit(text[0]) || text[0] == '-' || text[0] == '+') {
        //only member names are accepted (no undefined numeric values)
        return false;
      }

      object parsed;
      if (!Enum.TryParse(type, text, false, out parsed)) {
        return false;
      }

      value = parsed;
      return true;
    }

    private static bool TryParseNumber(string text, Type type, out object value) {

      value = null;
      CultureInfo invariant = CultureInfo.InvariantCulture;
      NumberStyles integer = NumberStyles.AllowLeadingSign;
      NumberStyles floating = NumberStyles.Float;

      if (type == typeof(byte)) {
        byte parsed;
        if (byte.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(sbyte)) {
        sbyte parsed;
        if (sbyte.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(short)) {
        short parsed;
        if (short.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(ushort)) {
        ushort parsed;
        if (ushort.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(int)) {
        int parsed;
        if (int.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(uint)) {
        uint parsed;
        if (uint.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(long)) {
        long parsed;
        if (long.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(ulong)) {
        ulong parsed;
        if (ulong.TryParse(text, integer, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(float)) {
        float parsed;
        if (float.TryParse(text, floating, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(double)) {
        double parsed;
        if (double.TryParse(text, floating, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }
      if (type == typeof(decimal)) {
        decimal parsed;
        if (decimal.TryParse(text, floating, invariant, out parsed)) {
          value = parsed;
          return true;
        }
        return false;
      }

      return false;
    }

    private static bool IsHexDigit(char value) {
      return (value >= '0' && value <= '9') || (value >= 'a' && value <= 'f') || (value >= 'A' && value <= 'F');
    }

  }

}
