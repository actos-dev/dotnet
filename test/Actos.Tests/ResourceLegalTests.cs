using Actos.Utils;

namespace Actos.Tests;

/// <summary>
/// Exercises the Legal resource: index retrieval and per-document fetch with optional language.
/// </summary>
public class ResourceLegalTests
{
    private const string IndexJson =
        "{\"version\":\"2026-09-01\",\"effective_date\":\"2026-09-01\",\"documents\":{" +
        "\"terms\":{\"url\":\"https://actos.example/legal/terms\",\"api_url\":\"/legal/terms\"}," +
        "\"privacy\":{\"url\":\"https://actos.example/legal/privacy\",\"api_url\":\"/legal/privacy\"}," +
        "\"cookies\":{\"url\":\"https://actos.example/legal/cookies\",\"api_url\":\"/legal/cookies\"}," +
        "\"rules\":{\"url\":\"https://actos.example/legal/rules\",\"api_url\":\"/legal/rules\"}}}";

    private const string DocumentJson =
        "{\"document\":\"terms\",\"lang\":\"en\",\"version\":\"2026-09-01\"," +
        "\"effective_date\":\"2026-09-01\",\"url\":\"https://actos.example/legal/terms\"," +
        "\"content\":\"# Terms of Service\"}";

    [Fact]
    public void Client_Exposes_Legal_Resource()
    {
        var handler = new ScriptedHttpMessageHandler();
        using var client = TestHarness.BuildClient(handler);

        Assert.NotNull(client.Legal);
    }

    [Fact]
    public async Task Index_Hits_Legal_And_Deserializes_Documents()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, IndexJson));
        using var client = TestHarness.BuildClient(handler);

        var index = await client.Legal.IndexAsync();

        Assert.Equal(HttpMethod.Get, handler.LastRequest!.Method);
        Assert.Equal("/legal", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.Equal("2026-09-01", index.Version);
        Assert.Equal("/legal/terms", index.Documents.Terms.ApiUrl);
        Assert.Equal("/legal/privacy", index.Documents.Privacy.ApiUrl);
        Assert.Equal("/legal/cookies", index.Documents.Cookies.ApiUrl);
        Assert.Equal("/legal/rules", index.Documents.Rules.ApiUrl);
    }

    [Fact]
    public async Task GetDocument_Sends_Optional_Lang_Query()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, DocumentJson));
        handler.Enqueue(TestHarness.JsonResponse(200, DocumentJson));
        using var client = TestHarness.BuildClient(handler);

        var doc = await client.Legal.GetDocumentAsync(LegalDocument.Terms, lang: "en");
        Assert.Equal("/legal/terms", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Contains("lang=en", handler.LastRequest.RequestUri.Query);
        Assert.Equal("terms", doc.Document);
        Assert.Equal("# Terms of Service", doc.Content);

        await client.Legal.GetDocumentAsync(LegalDocument.Privacy);
        Assert.Equal("/legal/privacy", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(string.Empty, handler.LastRequest.RequestUri.Query);
    }
}
