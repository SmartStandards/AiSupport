using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Web.UJMW;

namespace AI.SmartStandards {

  /// <summary>
  /// Integration tests (in-process ASP.NET Core + real UJMW dynamic controller) for declarative MCP resources.
  /// </summary>
  [TestClass()]
  public class McpResourcesTest {

    private const string _ApiGroup = "resourcetest";
    private const string _UriBase = "mcp://resources/resourcetest/";

    [TestMethod()]
    public void ResourcesAreDiscoveredSeparatelyFromToolsAndTemplates() {

      McpResourceTestService service = new McpResourceTestService();
      WebApplication app = StartHost(service, RegisterDefaultResources);

      try {
        HttpClient client = app.GetTestClient();

        JObject initialize = Invoke(client, "initialize", new JObject());
        Assert.IsNotNull(initialize["result"]["capabilities"]["resources"]);
        Assert.IsNull(initialize["result"]["capabilities"]["prompts"], "Prompts are only announced for skills.");

        JArray resources = (JArray)Invoke(client, "resources/list", new JObject())["result"]["resources"];
        List<string> resourceUris = new List<string>();
        foreach (JToken resource in resources) {
          resourceUris.Add(resource["uri"].Value<string>());
        }
        CollectionAssert.AreEquivalent(
          new string[] { _UriBase + "GetCategories", _UriBase + "GetNothing", _UriBase + "Fail" },
          resourceUris.ToArray()
        );
        Assert.AreEqual("application/json", resources[0]["mimeType"].Value<string>());
        Assert.AreEqual("text/plain", FindByName(resources, "GetNothing")["mimeType"].Value<string>());

        JArray templates = (JArray)Invoke(client, "resources/templates/list", new JObject())["result"]["resourceTemplates"];
        Assert.AreEqual(3, templates.Count);
        Assert.AreEqual(
          _UriBase + "DescribeValues{?text,optionalText,number,ratio,moment,id,kind,filter,numbers,tags,missing}",
          FindByName(templates, "DescribeValues")["uriTemplate"].Value<string>()
        );
        Assert.AreEqual(_UriBase + "ActiveFilters{?category,pageNumber}", FindByName(templates, "ActiveFilters")["uriTemplate"].Value<string>());
        Assert.AreEqual("application/octet-stream", FindByName(templates, "GetBlob")["mimeType"].Value<string>());
        Assert.IsNull(FindByName(templates, "DescribeValues")["uri"]);

        Assert.AreEqual(0, service.CallCount, "Discovery must never call the service.");

        HttpResponseMessage indexPage = client.GetAsync("/mcp").Result;
        string html = indexPage.Content.ReadAsStringAsync().Result;
        StringAssert.Contains(html, "<h2>Resources</h2>");
        StringAssert.Contains(html, "<h2>Resource Templates</h2>");
        StringAssert.Contains(html, _UriBase + "ActiveFilters{?category,pageNumber}");
      } finally {
        StopHost(app);
      }

    }

    [TestMethod()]
    public void ResourceRegistrationSuppressesOrRetainsTheOriginalTool() {

      McpResourceTestService service = new McpResourceTestService();
      WebApplication app = StartHost(service, RegisterDefaultResources);

      try {
        HttpClient client = app.GetTestClient();

        JArray tools = (JArray)Invoke(client, "tools/list", new JObject())["result"]["tools"];
        string describeToolName = null;
        string countToolName = null;
        foreach (JToken tool in tools) {
          string name = tool["name"].Value<string>();
          Assert.IsFalse(name.IndexOf("GetCategories", StringComparison.OrdinalIgnoreCase) >= 0, "Suppressed tool listed: " + name);
          Assert.IsFalse(name.IndexOf("FindFilters", StringComparison.OrdinalIgnoreCase) >= 0, "Suppressed tool listed: " + name);
          Assert.IsFalse(name.IndexOf("GetBlob", StringComparison.OrdinalIgnoreCase) >= 0, "Suppressed tool listed: " + name);
          if (name.IndexOf("DescribeValues", StringComparison.OrdinalIgnoreCase) >= 0) {
            describeToolName = name;
          }
          if (name.IndexOf("CountCalls", StringComparison.OrdinalIgnoreCase) >= 0) {
            countToolName = name;
          }
        }
        Assert.IsNotNull(describeToolName, "keepAlsoAsTool: true must retain the original tool.");
        Assert.IsNotNull(countToolName, "Operations without resource registration must remain tools.");

        //the retained tool keeps its original signature (all contract parameters)
        JToken describeTool = FindByName(tools, describeToolName);
        Assert.IsNotNull(describeTool["inputSchema"]["properties"]["optionalText"]);

        //a suppressed tool cannot be called by guessing its former name
        string guessedName = describeToolName.Replace("DescribeValues", "GetCategories");
        JObject guessedCall = Invoke(client, "tools/call", new JObject(new JProperty("name", guessedName), new JProperty("arguments", new JObject())));
        Assert.AreEqual(-32602, guessedCall["error"]["code"].Value<int>());
        Assert.AreEqual(0, service.CallCount);
      } finally {
        StopHost(app);
      }

    }

    [TestMethod()]
    public void ReadMapsResultTypesWithoutEnvelopeOrDoubleEncoding() {

      McpResourceTestService service = new McpResourceTestService();
      WebApplication app = StartHost(service, RegisterDefaultResources);

      try {
        HttpClient client = app.GetTestClient();

        JObject categories = Read(client, _UriBase + "GetCategories");
        JObject content = (JObject)categories["result"]["contents"][0];
        Assert.AreEqual(_UriBase + "GetCategories", content["uri"].Value<string>());
        Assert.AreEqual("application/json", content["mimeType"].Value<string>());
        Assert.AreEqual("[\"alpha\",\"beta\"]", content["text"].Value<string>());
        Assert.IsNull(content["blob"]);

        //scheme/authority are case-insensitive, the requested URI is returned unchanged
        JObject upperCase = Read(client, "MCP://Resources/resourcetest/GetCategories");
        Assert.AreEqual("MCP://Resources/resourcetest/GetCategories", upperCase["result"]["contents"][0]["uri"].Value<string>());

        JObject blob = Read(client, _UriBase + "GetBlob?size=3");
        Assert.AreEqual("application/octet-stream", blob["result"]["contents"][0]["mimeType"].Value<string>());
        Assert.AreEqual("AQID", blob["result"]["contents"][0]["blob"].Value<string>());
        Assert.IsNull(blob["result"]["contents"][0]["text"]);

        JObject nothing = Read(client, _UriBase + "GetNothing");
        Assert.AreEqual("application/json", nothing["result"]["contents"][0]["mimeType"].Value<string>());
        Assert.AreEqual("null", nothing["result"]["contents"][0]["text"].Value<string>());

        JObject text = Read(client, BuildDescribeUri("plain \"quoted\" text", "x"));
        Assert.AreEqual("text/plain", text["result"]["contents"][0]["mimeType"].Value<string>());
        Assert.AreEqual("plain \"quoted\" text", text["result"]["contents"][0]["text"].Value<string>());
      } finally {
        StopHost(app);
      }

    }

    [TestMethod()]
    public void UriValuesRoundTripExactly() {

      McpResourceTestService service = new McpResourceTestService();
      WebApplication app = StartHost(service, RegisterDefaultResources);

      try {
        HttpClient client = app.GetTestClient();

        string text = "~Grüße 😀 a+b%c&d=e?f#g/~~null";
        JObject read = Read(client, BuildDescribeUri(text, null));
        Assert.IsNull(read["error"], read.ToString());
        Assert.AreEqual(text, read["result"]["contents"][0]["text"].Value<string>());

        object[] values = service.LastValues;
        Assert.AreEqual(text, values[0]);
        Assert.IsNull(values[1], "'~null' must be decoded as null.");
        Assert.AreEqual(-42, values[2]);
        Assert.AreEqual(1.5d, values[3]);
        Assert.AreEqual(new DateTime(2024, 2, 29, 13, 14, 15, 123, DateTimeKind.Utc), ((DateTime)values[4]).ToUniversalTime());
        Assert.AreEqual(new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"), values[5]);
        Assert.AreEqual(McpResourceTestKind.Second, values[6]);
        McpResourceTestFilter filter = (McpResourceTestFilter)values[7];
        Assert.AreEqual("nested & \"quoted\"", filter.Category);
        Assert.IsTrue(filter.Active);
        Assert.AreEqual("child", filter.Child.Category);
        CollectionAssert.AreEqual(new int[] { 1, 2, 3 }, (int[])values[8]);
        Assert.AreEqual("x=y&z", ((Dictionary<string, string>)values[9])["a b"]);
        Assert.IsNull(values[10]);

        //empty string, literal 'null' text and a literal '~null' text (escaped as '~~null')
        Read(client, BuildDescribeUri("", "null"));
        Assert.AreEqual("", service.LastValues[0]);
        Assert.AreEqual("null", service.LastValues[1]);
        Read(client, BuildDescribeUri("~null", "~"));
        Assert.AreEqual("~null", service.LastValues[0]);
        Assert.AreEqual("~", service.LastValues[1]);

        //parameter order is irrelevant
        string reordered =
          _UriBase + "DescribeValues?missing=7&tags=%7B%7D&numbers=%5B%5D&filter=null&kind=First&id=0f8fad5b-d9cb-469f-a165-70867728950e" +
          "&moment=2024-02-29T13%3A14%3A15Z&ratio=-0.25&number=0&optionalText=a+b&text=c%2Bd";
        JObject reorderedRead = Read(client, reordered);
        Assert.IsNull(reorderedRead["error"], reorderedRead.ToString());
        Assert.AreEqual("c+d", service.LastValues[0]);
        Assert.AreEqual("a+b", service.LastValues[1], "'+' is a literal plus (not a space).");
        Assert.AreEqual(-0.25d, service.LastValues[3]);
        Assert.IsNull(service.LastValues[7]);
        Assert.AreEqual(7, service.LastValues[10]);
      } finally {
        StopHost(app);
      }

    }

    [TestMethod()]
    public void AdapterInjectsHiddenConstantsAndCallsTheServiceExactlyOnce() {

      McpResourceTestService service = new McpResourceTestService();
      WebApplication app = StartHost(service, RegisterDefaultResources);

      try {
        HttpClient client = app.GetTestClient();

        JObject read = Read(client, _UriBase + "ActiveFilters?pageNumber=3&category=books");
        Assert.IsNull(read["error"], read.ToString());
        Assert.AreEqual(1, service.CallCount);

        McpResourceTestFilter filter = (McpResourceTestFilter)service.LastFindArguments[0];
        Assert.AreEqual("books", filter.Category);
        Assert.IsTrue(filter.Active);
        Assert.AreEqual(2, service.LastFindArguments[1], "The computed page index must be passed.");
        Assert.AreEqual(50, service.LastFindArguments[2], "The hidden page size constant must be passed.");

        JArray result = JArray.Parse(read["result"]["contents"][0]["text"].Value<string>());
        Assert.AreEqual(50, ((JObject)result[0]).GetValue("PageSize", StringComparison.OrdinalIgnoreCase).Value<int>());

        //the client cannot override hidden constants
        JObject overridden = Read(client, _UriBase + "ActiveFilters?pageNumber=3&category=books&pageSize=999");
        Assert.AreEqual(-32602, overridden["error"]["code"].Value<int>());
        Assert.AreEqual(1, service.CallCount);
      } finally {
        StopHost(app);
      }

    }

    [TestMethod()]
    public void InvalidReadsAreRejectedWithoutExecutingTheTarget() {

      McpResourceTestService service = new McpResourceTestService();
      WebApplication app = StartHost(service, RegisterDefaultResources);

      try {
        HttpClient client = app.GetTestClient();

        string[] invalidParamUris = new string[] {
          _UriBase + "GetBlob",
          _UriBase + "GetBlob?size=1&size=2",
          _UriBase + "GetBlob?size=1&other=2",
          _UriBase + "GetBlob?size=abc",
          _UriBase + "GetBlob?size=%zz",
          _UriBase + "GetBlob?size=1&",
          _UriBase + "GetBlob?size=1&_=%7B%7D",
          _UriBase + "GetCategories?unexpected=1",
          _UriBase + "ActiveFilters?pageNumber=1&category=~x",
          _UriBase + "ActiveFilters?pageNumber=null&category=x",
          _UriBase + "GetBlob?size=" + new string('1', 9000)
        };
        foreach (string uri in invalidParamUris) {
          JObject response = Read(client, uri);
          Assert.IsNotNull(response["error"], "Expected an error for " + uri);
          Assert.AreEqual(-32602, response["error"]["code"].Value<int>(), uri);
          Assert.AreEqual(1, response["id"].Value<int>());
        }

        string[] unknownUris = new string[] {
          _UriBase + "Unknown",
          "mcp://resources/other/GetCategories",
          "mcp://other/resourcetest/GetCategories",
          _UriBase + "getcategories",
          "https://example.org/resourcetest/GetCategories"
        };
        foreach (string uri in unknownUris) {
          JObject response = Read(client, uri);
          Assert.AreEqual(-32002, response["error"]["code"].Value<int>(), uri);
        }

        Assert.AreEqual(0, service.CallCount, "Rejected reads must not execute the target.");

        JObject failure = Read(client, _UriBase + "Fail");
        Assert.AreEqual(-32603, failure["error"]["code"].Value<int>());
        Assert.AreEqual(1, service.CallCount);
      } finally {
        StopHost(app);
      }

    }

    [TestMethod()]
    public void InvalidRegistrationsAreRejected() {

      McpFacadeOptions options = new McpFacadeOptions();

      Assert.ThrowsException<ArgumentException>(() => options.Resource((IMcpResourceTestService x) => x.GetCategories().Length));
      Assert.ThrowsException<ArgumentException>(() => options.Resource((string x) => x.Trim()));
      Assert.ThrowsException<ArgumentException>(() => options.Resource((IMcpResourceTestService x, int _) => x.GetBlob(_)));
      Assert.ThrowsException<ArgumentException>(() => options.Resource((IMcpResourceTestService x) => x.GetBlob(x.CountCalls())));
      Assert.ThrowsException<ArgumentException>(() => options.Resource((IMcpResourceTestService x, int a, int a2) => x.GetBlob(a + a2), "bad name"));
      Assert.ThrowsException<ArgumentException>(() => options.Resource((IMcpResourceTestService x) => x.GetBlob(1), ""));

      //valid registrations: zero and several external parameters, both overloads, named argument
      options.Resource((IMcpResourceTestService x) => x.GetCategories());
      options.Resource((IMcpResourceTestService x, int size) => x.GetBlob(size), "Blob", keepAlsoAsTool: true);
    }

    [TestMethod()]
    public void UnresolvableAndDuplicateResourcesFailWithConfigurationErrors() {

      //operation not included into the facade
      WebApplication notIncluded = StartHost(new McpResourceTestService(), (McpFacadeOptions mcp) => {
        mcp.Resource((IMcpResourceTestService x) => x.GetCategories());
      }, false);
      try {
        JObject response = Invoke(notIncluded.GetTestClient(), "resources/list", new JObject());
        Assert.AreEqual(-32603, response["error"]["code"].Value<int>());
        StringAssert.Contains(response["error"]["message"].Value<string>(), "IncludeOperationsFromApiGroup");
      } finally {
        StopHost(notIncluded);
      }

      //two resources with the same URI identity
      WebApplication duplicate = StartHost(new McpResourceTestService(), (McpFacadeOptions mcp) => {
        mcp.Resource((IMcpResourceTestService x) => x.GetCategories(), "Same");
        mcp.Resource((IMcpResourceTestService x, int size) => x.GetBlob(size), "Same");
      });
      try {
        JObject response = Invoke(duplicate.GetTestClient(), "resources/templates/list", new JObject());
        Assert.AreEqual(-32603, response["error"]["code"].Value<int>());
        StringAssert.Contains(response["error"]["message"].Value<string>(), "same URI");
      } finally {
        StopHost(duplicate);
      }

    }

    [TestMethod()]
    public void ToolOnlyConfigurationIsUnchanged() {

      WebApplication app = StartHost(new McpResourceTestService(), null);

      try {
        HttpClient client = app.GetTestClient();
        JObject initialize = Invoke(client, "initialize", new JObject());
        Assert.IsNull(initialize["result"]["capabilities"]["resources"]);

        JArray tools = (JArray)Invoke(client, "tools/list", new JObject())["result"]["tools"];
        Assert.AreEqual(7, tools.Count);

        JArray templates = (JArray)Invoke(client, "resources/templates/list", new JObject())["result"]["resourceTemplates"];
        Assert.AreEqual(0, templates.Count);
      } finally {
        StopHost(app);
      }

    }

    [TestMethod()]
    public void RequestSideChannelIsPassedThroughTransparently() {

      List<KeyValuePair<string, string>> received = new List<KeyValuePair<string, string>>();
      UjmwHostConfiguration.ConfigureRequestSidechannel((c, cfg) => {
        cfg.AcceptUjmwUnderlineProperty();
        cfg.AcceptNoChannelProvided();
        cfg.ProcessDataVia((m, kvps) => {
          lock (received) {
            foreach (KeyValuePair<string, string> kvp in kvps) {
              received.Add(kvp);
            }
          }
        });
      });

      WebApplicationBuilder builder = WebApplication.CreateBuilder();
      builder.WebHost.UseTestServer();
      builder.Services.AddControllers().AddNewtonsoftJson();
      builder.Services.AddSingleton<IMcpResourceSideChannelTestService>(new McpResourceSideChannelTestService());
      builder.Services.AddDynamicUjmwControllers((r) => {
        r.AddControllerFor<IMcpResourceSideChannelTestService>((options) => {
          options.ControllerRoute = "sidechanneltest";
          options.ApiGroupName = "sidechanneltest";
          options.EnableRequestSidechannel = true;
          options.EnableResponseSidechannel = false;
        });
      });
      builder.Services.AddAiSupport((ai) => {
        ai.AddMcpFacade((mcp) => {
          mcp.RequestAuthenticator = (HttpContext context) => true;
          mcp.IncludeOperationsFromApiGroup("sidechanneltest");
          mcp.Resource((IMcpResourceSideChannelTestService x, int size) => x.GetBytes(size));
        });
      });

      WebApplication app = builder.Build();
      app.UseRouting();
      app.MapAiSupportMcpFacade();
      app.Start();

      string uriBase = "mcp://resources/sidechanneltest/";

      try {
        HttpClient client = app.GetTestClient();

        JArray templates = (JArray)Invoke(client, "resources/templates/list", new JObject())["result"]["resourceTemplates"];
        JToken blobTemplate = FindByName(templates, "GetBytes");
        Assert.AreEqual(uriBase + "GetBytes{?size}", blobTemplate["uriTemplate"].Value<string>(), "'_' is optional and not part of the template.");
        StringAssert.Contains(blobTemplate["description"].Value<string>(), "'_'");

        string sideChannel = Uri.EscapeDataString("{\"Tenant.Id\":\"t1\",\"Unknown.Key\":\"v\"}");
        JObject read = Read(client, uriBase + "GetBytes?size=2&_=" + sideChannel);
        Assert.IsNull(read["error"], read.ToString());
        Assert.AreEqual("AQI=", read["result"]["contents"][0]["blob"].Value<string>());

        lock (received) {
          CollectionAssert.Contains(received, new KeyValuePair<string, string>("Tenant.Id", "t1"));
          CollectionAssert.Contains(received, new KeyValuePair<string, string>("Unknown.Key", "v"));
        }

        JObject withoutSideChannel = Read(client, uriBase + "GetBytes?size=1");
        Assert.IsNull(withoutSideChannel["error"], withoutSideChannel.ToString());

        JObject invalidSideChannel = Read(client, uriBase + "GetBytes?size=1&_=" + Uri.EscapeDataString("{\"a\":1}"));
        Assert.AreEqual(-32602, invalidSideChannel["error"]["code"].Value<int>());
      } finally {
        StopHost(app);
      }

    }

    private static void RegisterDefaultResources(McpFacadeOptions mcp) {

      mcp.Resource((IMcpResourceTestService x) => x.GetCategories());
      mcp.Resource(
        (IMcpResourceTestService x, string text, string optionalText, int number, double ratio, DateTime moment, Guid id,
         McpResourceTestKind kind, McpResourceTestFilter filter, int[] numbers, Dictionary<string, string> tags, int? missing) =>
          x.DescribeValues(text, optionalText, number, ratio, moment, id, kind, filter, numbers, tags, missing),
        "DescribeValues", keepAlsoAsTool: true
      );
      mcp.Resource(
        (IMcpResourceTestService x, string category, int pageNumber) =>
          x.FindFilters(new McpResourceTestFilter { Category = category, Active = true }, pageNumber - 1, 50),
        "ActiveFilters"
      );
      mcp.Resource((IMcpResourceTestService x, int size) => x.GetBlob(size));
      mcp.Resource((IMcpResourceTestService x) => x.GetNothing());
      mcp.Resource((IMcpResourceTestService x) => x.Fail());
    }

    private static string BuildDescribeUri(string text, string optionalText) {

      string encodedOptionalText = "~null";
      if (optionalText != null) {
        encodedOptionalText = Encode(optionalText);
      }

      return _UriBase + "DescribeValues" +
        "?text=" + Encode(text) +
        "&optionalText=" + encodedOptionalText +
        "&number=-42" +
        "&ratio=1.5" +
        "&moment=" + Uri.EscapeDataString("2024-02-29T13:14:15.1230000Z") +
        "&id=0f8fad5b-d9cb-469f-a165-70867728950e" +
        "&kind=Second" +
        "&filter=" + Uri.EscapeDataString("{\"Category\":\"nested & \\\"quoted\\\"\",\"Active\":true,\"Child\":{\"Category\":\"child\"}}") +
        "&numbers=" + Uri.EscapeDataString("[1,2,3]") +
        "&tags=" + Uri.EscapeDataString("{\"a b\":\"x=y&z\"}") +
        "&missing=null";
    }

    /// <summary>
    /// Encodes a string value according to the documented null/escape convention ('~' prefix is doubled).
    /// </summary>
    private static string Encode(string text) {
      if (text.StartsWith("~", StringComparison.Ordinal)) {
        text = "~" + text;
      }
      return Uri.EscapeDataString(text);
    }

    private static JToken FindByName(JArray items, string name) {
      foreach (JToken item in items) {
        if (string.Equals(item["name"].Value<string>(), name, StringComparison.Ordinal)) {
          return item;
        }
      }
      Assert.Fail("No item named '" + name + "'.");
      return null;
    }

    private static WebApplication StartHost(McpResourceTestService service, Action<McpFacadeOptions> configure) {
      return StartHost(service, configure, true);
    }

    private static WebApplication StartHost(McpResourceTestService service, Action<McpFacadeOptions> configure, bool includeApiGroup) {

      WebApplicationBuilder builder = WebApplication.CreateBuilder();
      builder.WebHost.UseTestServer();
      builder.Services.AddControllers().AddNewtonsoftJson();
      builder.Services.AddSingleton<IMcpResourceTestService>(service);
      builder.Services.AddDynamicUjmwControllers((r) => {
        r.AddControllerFor<IMcpResourceTestService>((options) => {
          options.ControllerRoute = _ApiGroup;
          options.ApiGroupName = _ApiGroup;
          options.EnableRequestSidechannel = false;
          options.EnableResponseSidechannel = false;
        });
      });
      builder.Services.AddAiSupport((ai) => {
        ai.AddMcpFacade((mcp) => {
          mcp.RequestAuthenticator = (HttpContext context) => true;
          if (includeApiGroup) {
            mcp.IncludeOperationsFromApiGroup(_ApiGroup);
          }
          if (configure != null) {
            configure.Invoke(mcp);
          }
        });
      });

      WebApplication app = builder.Build();
      app.UseRouting();
      app.MapControllers();
      app.MapAiSupportMcpFacade();
      app.Start();

      return app;
    }

    private static void StopHost(WebApplication app) {
      app.StopAsync().Wait();
      app.DisposeAsync().AsTask().Wait();
    }

    private static JObject Read(HttpClient client, string uri) {
      return Invoke(client, "resources/read", new JObject(new JProperty("uri", uri)));
    }

    private static JObject Invoke(HttpClient client, string method, JObject parameters) {

      JObject request = new JObject();
      request["jsonrpc"] = "2.0";
      request["id"] = 1;
      request["method"] = method;
      request["params"] = parameters;

      StringContent body = new StringContent(request.ToString(), Encoding.UTF8, "application/json");
      HttpResponseMessage response = client.PostAsync("/mcp", body).Result;

      return JObject.Parse(response.Content.ReadAsStringAsync().Result);
    }

  }

}
