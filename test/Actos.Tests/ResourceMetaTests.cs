namespace Actos.Tests;

/// <summary>
/// Exercises the Meta resource: liveness health, readiness, and server version, verifying each
/// method hits the correct path and deserializes its model.
/// </summary>
public class ResourceMetaTests
{
    [Fact]
    public async Task Health_Hits_Health_Path_And_Deserializes_Status()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, "{ \"status\": \"ok\" }"));
        using var transport = new Actos.Transport.Transport(
            TestHarness.TestBaseUrl, TestHarness.TestApiKey, handler, maxRetries: 1);
        var meta = new Actos.Resources.MetaResource(transport);

        var health = await meta.HealthAsync();

        Assert.Equal("/health", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
        Assert.Equal("ok", health.Status);
    }

    [Fact]
    public async Task Ready_Hits_Ready_Path_And_Deserializes_Checks()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(
            200,
            "{\"status\":\"ready\",\"database\":{\"status\":\"up\"},\"redis\":{\"status\":\"up\"},\"storage\":{\"status\":\"up\"}}"));
        using var transport = new Actos.Transport.Transport(
            TestHarness.TestBaseUrl, TestHarness.TestApiKey, handler, maxRetries: 1);
        var meta = new Actos.Resources.MetaResource(transport);

        var ready = await meta.ReadyAsync();

        Assert.Equal("/health/ready", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
        Assert.Equal("ready", ready.Status);
        Assert.Equal("up", ready.Database.Status);
        Assert.Equal("up", ready.Redis.Status);
        Assert.Equal("up", ready.Storage.Status);
    }

    [Fact]
    public async Task Version_Hits_Version_Path_And_Deserializes_Members()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(
            200,
            "{\"name\":\"actos-api\",\"version\":\"0.1.0\",\"git_sha\":\"abc1234\",\"api_version\":\"v1\"}"));
        using var transport = new Actos.Transport.Transport(
            TestHarness.TestBaseUrl, TestHarness.TestApiKey, handler, maxRetries: 1);
        var meta = new Actos.Resources.MetaResource(transport);

        var version = await meta.VersionAsync();

        Assert.Equal("/version", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
        Assert.Equal("actos-api", version.Name);
        Assert.Equal("v1", version.ApiVersion);
        Assert.Equal("abc1234", version.GitSha);
        Assert.Equal("0.1.0", version.VersionValue);
    }

    [Fact]
    public async Task Limits_Hits_Limits_Path_And_Deserializes_All_Sections()
    {
        const string limitsJson = """
            {
              "community": {
                "description_max_length": 500,
                "max_per_owner": 5,
                "name_max_length": 32,
                "name_min_length": 3,
                "name_pattern": "^[a-z0-9-]+$"
              },
              "content": {
                "body_max_length": 20000,
                "title_max_length": 200
              },
              "media": {
                "allowed_image_types": ["image/jpeg", "image/png", "image/gif", "image/webp"],
                "max_bytes_per_image": 5242880,
                "max_dimension_px": 4096,
                "max_images_per_content": 4,
                "max_pixels": 16777216
              },
              "profile": {
                "bio_max_length": 500,
                "display_name_max_length": 64,
                "username_max_length": 32,
                "username_min_length": 3,
                "username_pattern": "^[a-z0-9_-]+$"
              },
              "tags": {
                "max_length": 32,
                "max_per_post": 10,
                "min_length": 1,
                "pattern": "^[a-z0-9-]+$"
              }
            }
            """;

        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, limitsJson));
        using var client = TestHarness.BuildClient(handler);

        var limits = await client.Meta.LimitsAsync();

        Assert.Equal("/limits", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
        Assert.Equal(5, limits.Community.MaxPerOwner);
        Assert.Equal(20000, limits.Content.BodyMaxLength);
        Assert.Equal(4, limits.Media.MaxImagesPerContent);
        Assert.Equal(16777216L, limits.Media.MaxPixels);
        Assert.Contains("image/webp", limits.Media.AllowedImageTypes);
        Assert.Equal(64, limits.Profile.DisplayNameMaxLength);
        Assert.Equal(10, limits.Tags.MaxPerPost);
    }
}