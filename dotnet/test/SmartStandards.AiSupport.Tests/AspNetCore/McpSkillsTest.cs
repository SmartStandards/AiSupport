using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;

namespace AI.SmartStandards {

  [TestClass()]
  public class McpSkillsTest {

    [TestMethod()]
    public void DescriptionIsExtractedFromFoldedTruncatedOrPlainHeaders() {

      Dictionary<string, string> headers = new Dictionary<string, string>();
      headers["folded"] = "---\r\nname: foo\r\ndescription: >\r\n  first line\r\n  second line\r\n---\r\nbody";
      headers["truncated"] = "---\nname: 'bar'\ndescription: \"quoted\"\nlicense: MIT\nnot clo";
      headers["plain"] = "  plain description ";

      DelegateBasedSkillSource source = new DelegateBasedSkillSource(
        () => new string[] { "folded", "truncated", "plain" },
        (string name) => headers[name],
        (string name) => headers[name],
        0
      );

      Assert.AreEqual("first line second line", source.GetSkillDescription("folded"));
      Assert.AreEqual("quoted", source.GetSkillDescription("truncated"));
      Assert.AreEqual("plain description", source.GetSkillDescription("plain"));
    }

    [TestMethod()]
    public void AgentSkillsDirectorySourceListsSkillFolders() {

      string root = Path.Combine(Path.GetTempPath(), "McpSkillsTest_" + Guid.NewGuid().ToString("N"));

      try {

        Directory.CreateDirectory(Path.Combine(root, "alpha"));
        Directory.CreateDirectory(Path.Combine(root, "no-skill"));
        File.WriteAllText(Path.Combine(root, "alpha", "SKILL.md"), "---\nname: alpha\ndescription: Alpha skill\n---\n\nAlpha body");
        File.WriteAllText(Path.Combine(root, "no-skill", "readme.md"), "nothing");

        AgentSkillsDirectorySource source = new AgentSkillsDirectorySource(root);

        CollectionAssert.AreEqual(new string[] { "alpha" }, source.GetSkillNames());
        Assert.AreEqual("Alpha skill", source.GetSkillDescription("alpha"));
        StringAssert.Contains(source.GetSkillContent("alpha"), "Alpha body");
        Assert.IsNull(source.GetSkillContent("no-skill"));
        Assert.IsNull(source.GetSkillContent(".."));
        Assert.IsNull(source.GetSkillContent(@"..\alpha"));
      } finally {
        Directory.Delete(root, true);
      }

    }

    [TestMethod()]
    public void EmbeddedSkillFileSourcePrefersFrontMatterNameAndSkipsFolderFiles() {

      EmbeddedSkillFileSource source = new EmbeddedSkillFileSource(Assembly.GetExecutingAssembly(), "AI.SmartStandards.AspNetCore.SkillFiles");

      string[] names = source.GetSkillNames();
      Array.Sort(names, StringComparer.Ordinal);

      CollectionAssert.AreEqual(new string[] { "demo-skill", "flat-skill" }, names);
      Assert.AreEqual("Demonstrates an embedded Agent Skills folder with a folded description.", source.GetSkillDescription("demo-skill"));
      Assert.AreEqual("A flat skill file without a name in its header.", source.GetSkillDescription("flat-skill"));
      StringAssert.Contains(source.GetSkillContent("demo-skill"), "Body of the demo skill.");
      Assert.IsNull(source.GetSkillContent("reference"));
    }

    [TestMethod()]
    public void DelegateBasedSkillSourceCachesDelegateResults() {

      int listCount = 0;
      int headerCount = 0;
      int contentCount = 0;

      DelegateBasedSkillSource source = new DelegateBasedSkillSource(
        () => {
          listCount++;
          return new string[] { "one" };
        },
        (string name) => {
          headerCount++;
          return "---\nname: one\ndescription: First\n---\n";
        },
        (string name) => {
          contentCount++;
          return "content of " + name;
        }
      );

      for (int i = 0; i < 3; i++) {
        CollectionAssert.AreEqual(new string[] { "one" }, source.GetSkillNames());
        Assert.AreEqual("First", source.GetSkillDescription("one"));
        Assert.AreEqual("content of one", source.GetSkillContent("one"));
      }

      Assert.AreEqual(1, listCount);
      Assert.AreEqual(1, headerCount);
      Assert.AreEqual(1, contentCount);

      source.InvalidateCache();
      source.GetSkillNames();
      Assert.AreEqual(2, listCount);
    }

    [TestMethod()]
    public void DelegateBasedSkillSourceAcceptsAfsCompatibleMethodGroups() {

      FakeAfsRepository repository = new FakeAfsRepository();
      repository.AddFile("/.agents/skills/git-skill/SKILL.md", "---\nname: git-skill\ndescription: From git\n---\n\n" + new string('x', 5000));
      repository.AddFile("/.agents/skills/git-skill/assets/other.md", "not a skill");
      repository.AddFile("/readme.md", "not a skill");

      // Usage scenario: the methods of an 'IAfsRepository' are passed directly as method groups.
      DelegateBasedSkillSource source = new DelegateBasedSkillSource(
        repository.ListAllFiles,
        repository.TryBeginPullFileContent,
        repository.TryPullFileContent,
        repository.ContentOperationComplete
      );

      CollectionAssert.AreEqual(new string[] { "git-skill" }, source.GetSkillNames());
      Assert.AreEqual("From git", source.GetSkillDescription("git-skill"));
      Assert.AreEqual(2000, repository.LastPulledByteCount, "Only the header must be pulled for the description.");

      string content = source.GetSkillContent("git-skill");
      Assert.IsTrue(content.EndsWith(new string('x', 5000), StringComparison.Ordinal));
      Assert.AreEqual(0, repository.OpenOperationCount, "All content access operations must be completed.");
      Assert.AreEqual("FileFullName", repository.LastSortingAttributeName);
    }

    [TestMethod()]
    public void McpEndpointDeliversSkillsAsResourcesAndPrompts() {

      WebApplication app = StartMcpHost((mcp) => {
        mcp.ExposeSkills(
          new DelegateBasedSkillSource(
            () => new string[] { "first", "shared" },
            (string name) => "Description of " + name,
            (string name) => "Content of " + name
          )
        ).ExposeSkills(
          new DelegateBasedSkillSource(
            () => new string[] { "shared", "second" },
            (string name) => "Other " + name,
            (string name) => "Other content of " + name
          )
        );
      });

      try {

        HttpClient client = app.GetTestClient();

        JObject initialize = Invoke(client, "initialize", new JObject());
        Assert.IsNotNull(initialize["result"]["capabilities"]["resources"]);
        Assert.IsNotNull(initialize["result"]["capabilities"]["prompts"]);
        StringAssert.Contains(initialize["result"]["instructions"].Value<string>(), "- first: Description of first");

        JArray resources = (JArray)Invoke(client, "resources/list", new JObject())["result"]["resources"];
        Assert.AreEqual(3, resources.Count);
        Assert.AreEqual("skill://first/SKILL.md", resources[0]["uri"].Value<string>());
        Assert.AreEqual("Description of shared", resources[1]["description"].Value<string>(), "The first registered source must win.");
        Assert.AreEqual("text/markdown", resources[2]["mimeType"].Value<string>());

        JObject read = Invoke(client, "resources/read", new JObject(new JProperty("uri", "skill://second/SKILL.md")));
        Assert.AreEqual("Other content of second", read["result"]["contents"][0]["text"].Value<string>());

        JObject missing = Invoke(client, "resources/read", new JObject(new JProperty("uri", "skill://unknown/SKILL.md")));
        Assert.AreEqual(-32002, missing["error"]["code"].Value<int>());

        JArray prompts = (JArray)Invoke(client, "prompts/list", new JObject())["result"]["prompts"];
        Assert.AreEqual(3, prompts.Count);

        JObject prompt = Invoke(client, "prompts/get", new JObject(new JProperty("name", "first")));
        Assert.AreEqual("Content of first", prompt["result"]["messages"][0]["content"]["text"].Value<string>());

        JObject templates = Invoke(client, "resources/templates/list", new JObject());
        Assert.AreEqual(0, ((JArray)templates["result"]["resourceTemplates"]).Count);

        HttpResponseMessage indexPage = client.GetAsync("/mcp").Result;
        StringAssert.Contains(indexPage.Content.ReadAsStringAsync().Result, "skill://second/SKILL.md");
      } finally {
        app.StopAsync().Wait();
        app.DisposeAsync().AsTask().Wait();
      }

    }

    [TestMethod()]
    public void InitializeWithoutSkillSourcesDoesNotAnnounceSkills() {

      WebApplication app = StartMcpHost(null);

      try {
        JObject initialize = Invoke(app.GetTestClient(), "initialize", new JObject());
        Assert.IsNull(initialize["result"]["capabilities"]["resources"]);
        Assert.IsNull(initialize["result"]["instructions"]);
      } finally {
        app.StopAsync().Wait();
        app.DisposeAsync().AsTask().Wait();
      }

    }

    private static WebApplication StartMcpHost(Action<McpFacadeOptions> configure) {

      WebApplicationBuilder builder = WebApplication.CreateBuilder();
      builder.WebHost.UseTestServer();
      builder.Services.AddControllers().AddNewtonsoftJson();
      builder.Services.AddAiSupport((ai) => {
        ai.AddMcpFacade((mcp) => {
          mcp.RequestAuthenticator = (HttpContext context) => true;
          if (configure != null) {
            configure.Invoke(mcp);
          }
        });
      });

      WebApplication app = builder.Build();
      app.UseRouting();
      app.MapAiSupportMcpFacade();
      app.Start();

      return app;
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

    /// <summary>
    /// Mimics the relevant methods of 'IAfsRepository' with identical signatures (incl. default values).
    /// </summary>
    private sealed class FakeAfsRepository {

      private readonly SortedDictionary<string, byte[]> _Files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
      private readonly Dictionary<string, string> _OpenOperations = new Dictionary<string, string>();
      private long _LastPulledByteCount;
      private string _LastSortingAttributeName;

      public long LastPulledByteCount {
        get {
          return _LastPulledByteCount;
        }
      }

      public string LastSortingAttributeName {
        get {
          return _LastSortingAttributeName;
        }
      }

      public int OpenOperationCount {
        get {
          return _OpenOperations.Count;
        }
      }

      public void AddFile(string fileKey, string content) {
        _Files[fileKey] = Encoding.UTF8.GetBytes(content);
      }

      public string[] ListAllFiles(string sortingAttributeName, int limit = 100, int skip = 0) {

        _LastSortingAttributeName = sortingAttributeName;
        List<string> keys = new List<string>(_Files.Keys);

        if (skip >= keys.Count) {
          return new string[0];
        }

        return keys.GetRange(skip, Math.Min(limit, keys.Count - skip)).ToArray();
      }

      public bool TryBeginPullFileContent(string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp) {

        contentType = null;
        contentSizeBytes = 0;
        contentPullOtp = null;

        byte[] content;

        if (!_Files.TryGetValue(fileKey, out content)) {
          return false;
        }

        contentType = "text/markdown";
        contentSizeBytes = content.Length;
        contentPullOtp = Guid.NewGuid().ToString();
        _OpenOperations.Add(contentPullOtp, fileKey);

        return true;
      }

      public bool TryPullFileContent(ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount) {

        content = null;
        string fileKey;

        if (contentPullOtp == null || !_OpenOperations.TryGetValue(contentPullOtp, out fileKey)) {
          return false;
        }

        _OpenOperations.Remove(contentPullOtp);
        byte[] fileContent = _Files[fileKey];
        long count = Math.Min(byteCount, fileContent.Length - byteOffset);
        content = new byte[count];
        Array.Copy(fileContent, byteOffset, content, 0, count);
        _LastPulledByteCount = count;

        if (willContinuePull) {
          contentPullOtp = Guid.NewGuid().ToString();
          _OpenOperations.Add(contentPullOtp, fileKey);
        }

        return true;
      }

      public void ContentOperationComplete(string contentPushOrPullOtp) {

        if (contentPushOrPullOtp != null) {
          _OpenOperations.Remove(contentPushOrPullOtp);
        }

      }

    }

  }

}
