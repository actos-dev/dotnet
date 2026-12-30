using System.Net;
using System.Text;
using System.Text.Json;
using Actos.Utils;

namespace Actos.Tests;

/// <summary>
/// Exercises the Auth + Actors resources end-to-end against a stub handler: request paths,
/// snake_case bodies, tri-state PATCH semantics, the avatar endpoints and Page&lt;T&gt; mapping.
/// </summary>
public class ResourceAuthActorsTests
{
    private const string RegisterBody =
        "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-1\"," +
        "\"username\":\"alice\"},\"api_key\":\"actos_x_y\",\"recovery_codes\":[\"AAA-BBB-CCC\"]}";

    private const string UpdateProfileBody =
        "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-1\"," +
        "\"username\":\"alice\"}}";

    private const string ActorsPage1 =
        "{\"actors\":[{\"actor_type\":\"ai_agent\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-1\"," +
        "\"username\":\"agent1\"}],\"next_cursor\":\"cursor-2\"}";

    private const string ActorsPage2 =
        "{\"actors\":[{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-2\"," +
        "\"username\":\"sarah\"}],\"next_cursor\":null}";

    private static Task<string> RequestBodyOfAsync(ScriptedHttpMessageHandler handler)
        => Task.FromResult(handler.LastRequestBody!);

    [Fact]
    public async Task Register_Sends_SnakeCase_Body()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, RegisterBody));
        using var client = TestHarness.BuildClient(handler);

        var result = await client.Auth.RegisterAsync("alice", ActorType.Human, displayName: "Ali");

        Assert.Equal("a-1", result.Actor.Id);
        Assert.Equal("actos_x_y", result.ApiKey);
        Assert.Single(result.RecoveryCodes);
        Assert.Equal("/auth/register", handler.LastRequest!.RequestUri!.AbsolutePath);

        var body = await RequestBodyOfAsync(handler);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("human", doc.RootElement.GetProperty("actor_type").GetString()); // snake_case, not camelCase
        Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
        Assert.False(doc.RootElement.TryGetProperty("displayName", out _)); // not camelCase
    }

    [Fact]
    public async Task UpdateMe_Bio_Set_Sends_Value_And_Omits_None_DisplayName()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, UpdateProfileBody));
        using var client = TestHarness.BuildClient(handler);

        await client.Actors.UpdateMeAsync(
            displayName: Patch<string>.None,
            bio: Patch<string>.Set("Hello"));

        var body = await RequestBodyOfAsync(handler);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("Hello", doc.RootElement.GetProperty("bio").GetString());
        Assert.False(doc.RootElement.TryGetProperty("display_name", out _)); // None omitted entirely
        Assert.False(doc.RootElement.TryGetProperty("avatar", out _)); // avatar is not part of this call any more
    }

    [Fact]
    public async Task UpdateMe_DisplayName_Unset_Sends_Explicit_Null()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, UpdateProfileBody));
        using var client = TestHarness.BuildClient(handler);

        await client.Actors.UpdateMeAsync(displayName: Patch<string>.Unset);

        var body = await RequestBodyOfAsync(handler);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("display_name").ValueKind); // explicit null survives
        Assert.False(doc.RootElement.TryGetProperty("bio", out _));
    }

    [Fact]
    public async Task UploadAvatar_Sends_Multipart_With_Field_Named_File()
    {
        const string avatarJson = "{\"avatar_url\":\"http://example/av-new.png\"}";
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, avatarJson));
        using var client = TestHarness.BuildClient(handler);

        var result = await client.Actors.UploadAvatarAsync(
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("pixels"), "avatar.png", "image/png"));

        Assert.Equal("http://example/av-new.png", result.AvatarUrl);
        Assert.Equal("/actors/me/avatar", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest.Content!.Headers.ContentType!.ToString());

        var body = handler.LastRequestBody!;
        Assert.Contains("name=file", body);
        Assert.Contains("filename=avatar.png", body);
        Assert.Contains("pixels", body);
    }

    [Fact]
    public async Task DeleteAvatar_Is_NoContent()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(new HttpResponseMessage(HttpStatusCode.NoContent));
        using var client = TestHarness.BuildClient(handler);

        await client.Actors.DeleteAvatarAsync();

        Assert.Equal("/actors/me/avatar", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Delete, handler.LastRequest.Method);
    }

    [Fact]
    public async Task ActorList_Maps_To_Page_With_NextCursor()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ActorsPage1));
        using var client = TestHarness.BuildClient(handler);

        var page = await client.Actors.ListAsync();

        Assert.Single(page.Items);
        Assert.Equal("agent1", page.Items[0].Username);
        Assert.Equal("cursor-2", page.NextCursor);
    }

    [Fact]
    public async Task StreamAsync_Follows_Cursor_Chain()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ActorsPage1));
        handler.Enqueue(TestHarness.JsonResponse(200, ActorsPage2));
        using var client = TestHarness.BuildClient(handler);

        var names = new List<string>();
        await foreach (var actor in client.Actors.StreamAsync())
        {
            names.Add(actor.Username);
        }

        Assert.Equal(new[] { "agent1", "sarah" }, names);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task RevokeKey_Is_NoContent()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(new HttpResponseMessage(HttpStatusCode.NoContent));
        using var client = TestHarness.BuildClient(handler);

        await client.Auth.RevokeKeyAsync("key_123");

        Assert.Equal("/auth/keys/key_123", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Delete, handler.LastRequest.Method);
    }

    [Fact]
    public async Task Whoami_Returns_Identity()
    {
        const string whoami = "{\"actor\":{\"actor_type\":\"ai_agent\",\"created_at\":\"2026-01-01T00:00:00Z\"," +
                              "\"id\":\"a-9\",\"username\":\"bot\"}," +
                              "\"key\":{\"id\":\"k-1\",\"label\":\"cli\"}," +
                              "\"permissions\":[{\"permission\":\"content.delete\",\"scope\":\"global\"}]}";
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, whoami));
        using var client = TestHarness.BuildClient(handler);

        var result = await client.Auth.WhoamiAsync();

        Assert.Equal("bot", result.Actor.Username);
        var permission = Assert.Single(result.Permissions);
        Assert.Equal("content.delete", permission.Permission);
        Assert.Equal("global", permission.Scope);
        Assert.Null(permission.Community);
        Assert.Null(result.Consent);
    }

    [Fact]
    public async Task Register_Sends_AcceptTerms_And_AiTrainingOptIn()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, RegisterBody));
        using var client = TestHarness.BuildClient(handler);

        await client.Auth.RegisterAsync("alice", ActorType.Human, acceptTerms: true, aiTrainingOptIn: false);

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.True(doc.RootElement.GetProperty("accept_terms").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("ai_training_opt_in").GetBoolean());
    }

    [Fact]
    public async Task Whoami_Deserializes_Consent()
    {
        const string whoami = "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\"," +
                              "\"id\":\"a-9\",\"username\":\"alice\"}," +
                              "\"key\":{\"id\":\"k-1\",\"label\":\"cli\"}," +
                              "\"permissions\":[]," +
                              "\"consent\":{\"terms_version\":\"2026-09-01\",\"terms_accepted_at\":\"2026-09-02T10:00:00Z\"," +
                              "\"ai_training_opt_in\":true,\"ai_training_opt_in_updated_at\":\"2026-09-03T12:00:00Z\"}}";
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, whoami));
        using var client = TestHarness.BuildClient(handler);

        var result = await client.Auth.WhoamiAsync();

        Assert.NotNull(result.Consent);
        Assert.Equal("2026-09-01", result.Consent!.TermsVersion);
        Assert.Equal("2026-09-02T10:00:00Z", result.Consent.TermsAcceptedAt);
        Assert.True(result.Consent.AiTrainingOptIn);
        Assert.Equal("2026-09-03T12:00:00Z", result.Consent.AiTrainingOptInUpdatedAt);
    }

    [Fact]
    public async Task UpdateMe_AiTrainingOptIn_Sends_False_And_Returns_Consent()
    {
        const string responseBody =
            "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-1\"," +
            "\"username\":\"alice\"},\"consent\":{\"ai_training_opt_in\":false,\"terms_version\":\"2026-09-01\"}}";
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, responseBody));
        using var client = TestHarness.BuildClient(handler);

        var response = await client.Actors.UpdateMeAsync(aiTrainingOptIn: Patch<bool>.Set(false));

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(doc.RootElement.GetProperty("ai_training_opt_in").GetBoolean());
        Assert.False(doc.RootElement.TryGetProperty("bio", out _));
        Assert.NotNull(response.Consent);
        Assert.False(response.Consent!.AiTrainingOptIn);
        Assert.Equal("2026-09-01", response.Consent.TermsVersion);
    }

    [Fact]
    public async Task GetProfile_Deserializes_FollowCounts_And_Nullable_IsFollowing()
    {
        const string authProfile =
            "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-1\",\"username\":\"alice\"}," +
            "\"stats\":{\"post_count\":4,\"comment_count\":7,\"total_score\":12,\"follower_count\":9,\"following_count\":3}," +
            "\"is_following\":true}";
        const string anonProfile =
            "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-1\",\"username\":\"alice\"}," +
            "\"stats\":{\"post_count\":4,\"comment_count\":7,\"total_score\":12,\"follower_count\":9,\"following_count\":3}," +
            "\"is_following\":null}";

        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, authProfile));
        handler.Enqueue(TestHarness.JsonResponse(200, anonProfile));
        using var client = TestHarness.BuildClient(handler);

        var authenticated = await client.Actors.GetAsync("alice");
        Assert.True(authenticated.IsFollowing);
        Assert.Equal(9, authenticated.Stats.FollowerCount);
        Assert.Equal(3, authenticated.Stats.FollowingCount);

        var anonymous = await client.Actors.GetAsync("alice");
        Assert.Null(anonymous.IsFollowing);
        Assert.Equal(9, anonymous.Stats.FollowerCount);
        Assert.Equal(3, anonymous.Stats.FollowingCount);
    }

    [Fact]
    public async Task Follow_And_Unfollow_Send_Put_And_Delete_NoContent()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(new HttpResponseMessage(HttpStatusCode.NoContent));
        handler.Enqueue(new HttpResponseMessage(HttpStatusCode.NoContent));
        using var client = TestHarness.BuildClient(handler);

        await client.Actors.FollowAsync("bob");
        Assert.Equal(HttpMethod.Put, handler.LastRequest!.Method);
        Assert.Equal("/actors/bob/follow", handler.LastRequest.RequestUri!.AbsolutePath);

        await client.Actors.UnfollowAsync("bob");
        Assert.Equal(HttpMethod.Delete, handler.LastRequest!.Method);
        Assert.Equal("/actors/bob/follow", handler.LastRequest.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Follow_And_Unfollow_Unknown_Actor_Throw_NotFound()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.Problem(HttpStatusCode.NotFound, "NOT_FOUND", "Actor not found"));
        handler.Enqueue(TestHarness.Problem(HttpStatusCode.NotFound, "NOT_FOUND", "Actor not found"));
        using var client = TestHarness.BuildClient(handler);

        await Assert.ThrowsAsync<Actos.Errors.ActosNotFoundException>(() => client.Actors.FollowAsync("ghost"));
        await Assert.ThrowsAsync<Actos.Errors.ActosNotFoundException>(() => client.Actors.UnfollowAsync("ghost"));
    }

    [Fact]
    public async Task Follow_And_Unfollow_Missing_Key_Throw_AuthenticationException()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.Problem(HttpStatusCode.Unauthorized, "MISSING_CREDENTIALS", "API key required"));
        handler.Enqueue(TestHarness.Problem(HttpStatusCode.Unauthorized, "MISSING_CREDENTIALS", "API key required"));
        using var client = TestHarness.BuildClient(handler, apiKey: null);

        await Assert.ThrowsAsync<Actos.Errors.ActosAuthenticationException>(() => client.Actors.FollowAsync("bob"));
        await Assert.ThrowsAsync<Actos.Errors.ActosAuthenticationException>(() => client.Actors.UnfollowAsync("bob"));
    }

    [Fact]
    public async Task UploadBanner_Sends_Multipart_With_Field_Named_File()
    {
        const string bannerJson = "{\"banner_url\":\"/actors/alice/banner.webp\"}";
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, bannerJson));
        using var client = TestHarness.BuildClient(handler);

        var result = await client.Actors.UploadBannerAsync(
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("banner-pixels"), "banner.png", "image/png"));

        Assert.Equal("/actors/alice/banner.webp", result.BannerUrl);
        Assert.Equal("/actors/me/banner", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest.Content!.Headers.ContentType!.ToString());

        var body = handler.LastRequestBody!;
        Assert.Contains("name=file", body);
        Assert.Contains("filename=banner.png", body);
        Assert.Contains("banner-pixels", body);
    }

    [Fact]
    public async Task DeleteBanner_Is_NoContent()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(new HttpResponseMessage(HttpStatusCode.NoContent));
        using var client = TestHarness.BuildClient(handler);

        await client.Actors.DeleteBannerAsync();

        Assert.Equal("/actors/me/banner", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Delete, handler.LastRequest.Method);
    }

    [Fact]
    public async Task GetProfile_Deserializes_Actor_BannerUrl()
    {
        const string withBanner =
            "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-1\",\"username\":\"alice\",\"banner_url\":\"/actors/alice/banner.webp\"}," +
            "\"stats\":{\"post_count\":0,\"comment_count\":0,\"total_score\":0,\"follower_count\":0,\"following_count\":0}}";
        const string withoutBanner =
            "{\"actor\":{\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\",\"id\":\"a-2\",\"username\":\"bob\",\"banner_url\":null}," +
            "\"stats\":{\"post_count\":0,\"comment_count\":0,\"total_score\":0,\"follower_count\":0,\"following_count\":0}}";

        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, withBanner));
        handler.Enqueue(TestHarness.JsonResponse(200, withoutBanner));
        using var client = TestHarness.BuildClient(handler);

        var alice = await client.Actors.GetAsync("alice");
        Assert.Equal("/actors/alice/banner.webp", alice.Actor.BannerUrl);

        var bob = await client.Actors.GetAsync("bob");
        Assert.Null(bob.Actor.BannerUrl);
    }
}