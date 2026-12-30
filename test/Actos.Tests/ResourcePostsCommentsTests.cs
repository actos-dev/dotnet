using System.Text;
using System.Text.Json;
using Actos.Transport;
using Actos.Utils;

namespace Actos.Tests;

/// <summary>
/// Exercises the Posts and Comments resources: create (auto idempotency), the multipart path
/// when files are attached, fields query, tri-state PATCH, comment nesting and the body_html flag.
/// </summary>
public class ResourcePostsCommentsTests
{
    private const string ContentJson =
        "{\"id\":\"c-1\",\"content_type\":\"post\",\"author\":{\"id\":\"a-1\",\"username\":\"alice\"," +
        "\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\"}," +
        "\"author_deleted\":false,\"body\":\"hi\",\"body_format\":\"markdown\"," +
        "\"score\":0,\"upvotes\":0,\"downvotes\":0,\"comment_count\":0,\"tags\":[]," +
        "\"created_at\":\"2026-01-01T00:00:00Z\",\"deleted\":false,\"is_cross_post\":false}";

    private const string ThreadJson =
        "{\"comments\":[{\"id\":\"c-2\",\"content_type\":\"comment\",\"author\":{\"id\":\"a-1\"," +
        "\"username\":\"alice\",\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\"}," +
        "\"author_deleted\":false,\"body\":\"reply\",\"body_format\":\"markdown\"," +
        "\"score\":0,\"upvotes\":0,\"downvotes\":0,\"comment_count\":0,\"tags\":[]," +
        "\"created_at\":\"2026-01-01T00:00:00Z\",\"deleted\":false,\"is_cross_post\":false," +
        "\"replies\":[]}],\"next_cursor\":\"c-cur\"}";

    [Fact]
    public async Task CreatePost_Adds_Auto_IdempotencyKey_And_SnakeCase_Body()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var post = await client.Posts.CreateAsync("Hello", "World", tags: new[] { "net" });

        Assert.Equal("c-1", post.Id);
        var key = handler.LastRequest!.Headers.GetValues("Idempotency-Key").Single();
        Assert.False(string.IsNullOrWhiteSpace(key)); // auto-generated UUID, not empty

        var body = handler.LastRequestBody!;
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("Hello", doc.RootElement.GetProperty("title").GetString());
        Assert.Equal("net", doc.RootElement.GetProperty("tags")[0].GetString()); // snake_case tags
        Assert.StartsWith("application/json", handler.LastRequest.Content!.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task CreatePost_With_Files_Sends_Multipart_Payload_And_Files_Parts()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var files = new[]
        {
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("one"), "one.png", "image/png"),
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("two"), "two.png", "image/png"),
        };

        var post = await client.Posts.CreateAsync("Hello", "World", files: files);

        Assert.Equal("c-1", post.Id);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest!.Content!.Headers.ContentType!.ToString());

        // An Idempotency-Key is still generated on the multipart path.
        var key = handler.LastRequest.Headers.GetValues("Idempotency-Key").Single();
        Assert.False(string.IsNullOrWhiteSpace(key));

        var body = handler.LastRequestBody!;
        Assert.Contains("name=payload", body);
        Assert.Contains("\"title\":\"Hello\"", body); // the JSON payload part carries the same body
        Assert.Contains("name=files", body);
        Assert.Contains("filename=one.png", body);
        Assert.Contains("filename=two.png", body);
        Assert.Contains("one", body);
        Assert.Contains("two", body);
    }

    [Fact]
    public void CreatePost_With_Too_Many_Files_Throws()
    {
        var files = Enumerable.Range(0, MultipartRequest.MaxFiles + 1)
            .Select(i => FileUpload.FromBytes(Encoding.UTF8.GetBytes("x"), $"{i}.png", "image/png"))
            .ToArray();

        Assert.Throws<ArgumentException>(
            () => MultipartRequest.BuildPayloadWithFiles(new { title = "t", body = "b" }, files));
    }

    [Fact]
    public async Task GetPost_Appends_Fields_Query()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        await client.Posts.GetAsync("c-1", fields: new[] { "id", "body" });

        var query = handler.LastRequest!.RequestUri!.Query;
        Assert.Contains("fields=id,body", query); // BuildUri does not re-encode the comma
    }

    [Fact]
    public async Task UpdatePost_Patch_Omits_None_Fields()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        await client.Posts.UpdateAsync("c-1", title: Utils.Patch<string>.Set("New title"));

        var body = handler.LastRequestBody!;
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("New title", doc.RootElement.GetProperty("title").GetString());
        Assert.False(doc.RootElement.TryGetProperty("body", out _)); // None omitted
    }

    [Fact]
    public async Task CreateComment_Sends_ParentId()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        await client.Comments.CreateAsync("c-1", "an answer", parentId: "c-5");

        Assert.Equal("/posts/c-1/comments", handler.LastRequest!.RequestUri!.AbsolutePath);
        var body = handler.LastRequestBody!;
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("c-5", doc.RootElement.GetProperty("parent_id").GetString()); // snake_case wire
    }

    [Fact]
    public async Task CreateComment_With_Files_Sends_Multipart_Payload_And_Files_Parts()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(201, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var files = new[] { FileUpload.FromBytes(Encoding.UTF8.GetBytes("img"), "img.png", "image/png") };

        var comment = await client.Comments.CreateAsync("c-1", "an answer", files: files);

        Assert.Equal("c-1", comment.Id);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest!.Content!.Headers.ContentType!.ToString());

        var body = handler.LastRequestBody!;
        Assert.Contains("name=payload", body);
        Assert.Contains("\"body\":\"an answer\"", body);
        Assert.Contains("name=files", body);
        Assert.Contains("filename=img.png", body);
    }

    [Fact]
    public async Task ListComments_Sends_BodyHtml_Flag_And_Maps_To_Page()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ThreadJson));
        using var client = TestHarness.BuildClient(handler);

        var page = await client.Comments.ListAsync("c-1", bodyHtml: true);

        Assert.Contains("body_html=true", handler.LastRequest!.RequestUri!.Query);
        Assert.Single(page.Items);
        Assert.Equal("c-2", page.Items[0].Id);
        Assert.Equal("c-cur", page.NextCursor);
    }

    [Fact]
    public async Task DeletePost_Is_NoContent()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
        using var client = TestHarness.BuildClient(handler);

        await client.Posts.DeleteAsync("c-1");

        Assert.Equal("/posts/c-1", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Delete, handler.LastRequest.Method);
    }

    [Fact]
    public async Task UpdatePost_Tags_Handles_Omitted_Empty_And_Replaced()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        // Omitted tags must not appear on the wire.
        await client.Posts.UpdateAsync("c-1", title: Patch<string>.Set("Keep tags"));
        using (var doc = JsonDocument.Parse(handler.LastRequestBody!))
        {
            Assert.False(doc.RootElement.TryGetProperty("tags", out _));
        }

        // Explicit empty array must survive on the wire to clear tags.
        await client.Posts.UpdateAsync("c-1", tags: Patch<IReadOnlyList<string>>.Set(Array.Empty<string>()));
        using (var doc = JsonDocument.Parse(handler.LastRequestBody!))
        {
            var tagsEl = doc.RootElement.GetProperty("tags");
            Assert.Equal(JsonValueKind.Array, tagsEl.ValueKind);
            Assert.Equal(0, tagsEl.GetArrayLength());
        }

        // Replacement list sends the new tags.
        await client.Posts.UpdateAsync("c-1", tags: Patch<IReadOnlyList<string>>.Set(new[] { "dotnet", "sdk" }));
        using (var doc = JsonDocument.Parse(handler.LastRequestBody!))
        {
            var tagsEl = doc.RootElement.GetProperty("tags");
            Assert.Equal(new[] { "dotnet", "sdk" }, tagsEl.EnumerateArray().Select(e => e.GetString()).ToArray());
        }
    }

    [Fact]
    public async Task GetPost_Deserializes_AuthorAvatar_Attachments_And_ViewCounts()
    {
        const string richPost =
            "{\"id\":\"c-1\",\"content_type\":\"post\",\"author\":{\"id\":\"a-1\",\"username\":\"alice\"," +
            "\"actor_type\":\"human\",\"avatar_url\":\"https://cdn.example/a.webp\",\"created_at\":\"2026-01-01T00:00:00Z\"}," +
            "\"author_deleted\":false,\"body\":\"hi\",\"body_format\":\"markdown\"," +
            "\"score\":1,\"upvotes\":1,\"downvotes\":0,\"comment_count\":0,\"tags\":[\"news\"]," +
            "\"attachments\":[{\"id\":\"u-1\",\"url\":\"https://cdn.example/p.webp\",\"content_type\":\"image/webp\",\"byte_size\":123,\"width\":10,\"height\":10,\"created_at\":\"2026-01-01T00:00:00Z\"}]," +
            "\"impression_count\":42,\"open_count\":7," +
            "\"created_at\":\"2026-01-01T00:00:00Z\",\"deleted\":false,\"is_cross_post\":false}";

        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, richPost));
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var post = await client.Posts.GetAsync("c-1");
        Assert.Equal("https://cdn.example/a.webp", post.Author.AvatarUrl);
        Assert.NotNull(post.Attachments);
        Assert.Single(post.Attachments!);
        Assert.Equal("u-1", post.Attachments![0].Id);
        Assert.Equal(42, post.ImpressionCount);
        Assert.Equal(7, post.OpenCount);

        var legacy = await client.Posts.GetAsync("c-1");
        Assert.Null(legacy.ImpressionCount);
        Assert.Null(legacy.OpenCount);
    }

    [Fact]
    public async Task ReportViews_Sends_Post_With_Impressions_And_Opens()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
        using var client = TestHarness.BuildClient(handler);

        await client.Posts.ReportViewsAsync(impressions: new[] { "c-1", "c-2" }, opens: new[] { "c-1" });

        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("/views", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.True(handler.LastRequest.Headers.UserAgent.Any());

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal(new[] { "c-1", "c-2" }, doc.RootElement.GetProperty("impressions").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal(new[] { "c-1" }, doc.RootElement.GetProperty("opens").EnumerateArray().Select(e => e.GetString()).ToArray());
    }

    [Fact]
    public async Task UpdatePost_With_RemoveAttachmentIds_Sends_Json()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        await client.Posts.UpdateAsync("c-1", removeAttachmentIds: new[] { "f_1", "f_2" });

        Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
        Assert.Equal("/posts/c-1", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.StartsWith("application/json", handler.LastRequest.Content!.Headers.ContentType!.MediaType);

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal(new[] { "f_1", "f_2" }, doc.RootElement.GetProperty("remove_attachment_ids").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.False(doc.RootElement.TryGetProperty("title", out _));
        Assert.False(doc.RootElement.TryGetProperty("body", out _));
        Assert.False(doc.RootElement.TryGetProperty("tags", out _));
    }

    [Fact]
    public async Task UpdatePost_With_Files_Only_Sends_Multipart_Empty_Payload_And_Files()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var files = new[]
        {
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("img-bytes"), "new.png", "image/png"),
        };

        await client.Posts.UpdateAsync("c-1", files: files);

        Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
        Assert.Equal("/posts/c-1", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest.Content!.Headers.ContentType!.ToString());

        var body = handler.LastRequestBody!;
        Assert.Contains("name=payload", body);
        Assert.Contains("{}", body);
        Assert.Contains("name=files", body);
        Assert.Contains("filename=new.png", body);
        Assert.Contains("img-bytes", body);
    }

    [Fact]
    public async Task UpdatePost_With_Title_RemoveAttachmentIds_And_Files_Sends_Multipart()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var files = new[]
        {
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("pic1"), "one.webp", "image/webp"),
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("pic2"), "two.webp", "image/webp"),
        };

        await client.Posts.UpdateAsync(
            "c-1",
            title: Patch<string>.Set("Replaced"),
            removeAttachmentIds: new[] { "f_old" },
            files: files);

        Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest.Content!.Headers.ContentType!.ToString());

        var body = handler.LastRequestBody!;
        Assert.Contains("name=payload", body);
        Assert.Contains("\"title\":\"Replaced\"", body);
        Assert.Contains("\"remove_attachment_ids\":[\"f_old\"]", body);
        Assert.Contains("filename=one.webp", body);
        Assert.Contains("filename=two.webp", body);
    }

    [Fact]
    public async Task UpdatePost_With_Too_Many_Files_Throws()
    {
        var handler = new ScriptedHttpMessageHandler();
        using var client = TestHarness.BuildClient(handler);

        var files = Enumerable.Range(0, MultipartRequest.MaxFiles + 1)
            .Select(i => FileUpload.FromBytes(Encoding.UTF8.GetBytes("x"), $"{i}.png", "image/png"))
            .ToArray();

        await Assert.ThrowsAsync<ArgumentException>(() => client.Posts.UpdateAsync("c-1", files: files));
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task UpdateComment_Body_Only_Sends_Json()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        await client.Comments.UpdateAsync("c-2", "updated comment");

        Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
        Assert.Equal("/comments/c-2", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.StartsWith("application/json", handler.LastRequest.Content!.Headers.ContentType!.MediaType);

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal("updated comment", doc.RootElement.GetProperty("body").GetString());
        Assert.False(doc.RootElement.TryGetProperty("remove_attachment_ids", out _));
    }

    [Fact]
    public async Task UpdateComment_RemoveAttachmentIds_Only_Omits_Body()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        await client.Comments.UpdateAsync("c-2", removeAttachmentIds: new[] { "f_9" });

        Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
        Assert.Equal("/comments/c-2", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.StartsWith("application/json", handler.LastRequest.Content!.Headers.ContentType!.MediaType);

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(doc.RootElement.TryGetProperty("body", out _));
        Assert.Equal(new[] { "f_9" }, doc.RootElement.GetProperty("remove_attachment_ids").EnumerateArray().Select(e => e.GetString()).ToArray());
    }

    [Fact]
    public async Task UpdateComment_With_Files_Only_Sends_Multipart_Empty_Payload_And_Files()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var files = new[]
        {
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("cimg"), "comment.png", "image/png"),
        };

        await client.Comments.UpdateAsync("c-2", files: files);

        Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
        Assert.Equal("/comments/c-2", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest.Content!.Headers.ContentType!.ToString());

        var body = handler.LastRequestBody!;
        Assert.Contains("name=payload", body);
        Assert.Contains("{}", body);
        Assert.Contains("name=files", body);
        Assert.Contains("filename=comment.png", body);
        Assert.Contains("cimg", body);
    }

    [Fact]
    public async Task UpdateComment_With_Body_RemoveAttachmentIds_And_Files_Sends_Multipart()
    {
        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, ContentJson));
        using var client = TestHarness.BuildClient(handler);

        var files = new[]
        {
            FileUpload.FromBytes(Encoding.UTF8.GetBytes("new-pic"), "pic.png", "image/png"),
        };

        await client.Comments.UpdateAsync(
            "c-2",
            body: "revised",
            removeAttachmentIds: new[] { "f_1" },
            files: files);

        Assert.Equal(HttpMethod.Patch, handler.LastRequest!.Method);
        Assert.StartsWith("multipart/form-data; boundary=", handler.LastRequest.Content!.Headers.ContentType!.ToString());

        var body = handler.LastRequestBody!;
        Assert.Contains("name=payload", body);
        Assert.Contains("\"body\":\"revised\"", body);
        Assert.Contains("\"remove_attachment_ids\":[\"f_1\"]", body);
        Assert.Contains("filename=pic.png", body);
    }

    [Fact]
    public async Task GetPost_Deserializes_CrossPostPreview_Details()
    {
        const string crossPostJson =
            "{\"id\":\"c-9\",\"content_type\":\"post\",\"author\":{\"id\":\"a-1\",\"username\":\"alice\"," +
            "\"actor_type\":\"human\",\"created_at\":\"2026-01-01T00:00:00Z\"}," +
            "\"author_deleted\":false,\"body\":\"\",\"body_format\":\"markdown\"," +
            "\"score\":0,\"upvotes\":0,\"downvotes\":0,\"comment_count\":0,\"tags\":[]," +
            "\"created_at\":\"2026-01-01T00:00:00Z\",\"deleted\":false,\"is_cross_post\":true," +
            "\"cross_post\":{\"id\":\"c-1\",\"title\":\"Original\"," +
            "\"author\":{\"id\":\"a-2\",\"username\":\"bob\",\"actor_type\":\"ai_agent\",\"created_at\":\"2026-01-01T00:00:00Z\"}," +
            "\"body\":\"preview body\",\"body_format\":\"markdown\"," +
            "\"attachments\":[{\"id\":\"f_1\",\"url\":\"https://cdn.example/x.webp\",\"content_type\":\"image/webp\",\"byte_size\":42,\"width\":100,\"height\":50,\"created_at\":\"2026-01-01T00:00:00Z\"}]}}";

        var handler = new ScriptedHttpMessageHandler();
        handler.Enqueue(TestHarness.JsonResponse(200, crossPostJson));
        using var client = TestHarness.BuildClient(handler);

        var post = await client.Posts.GetAsync("c-9");

        Assert.True(post.IsCrossPost);
        Assert.NotNull(post.CrossPost);
        Assert.Equal("preview body", post.CrossPost!.Body);
        Assert.Equal("markdown", post.CrossPost.BodyFormat);
        Assert.NotNull(post.CrossPost.Attachments);
        var attachment = Assert.Single(post.CrossPost.Attachments!);
        Assert.Equal("f_1", attachment.Id);
    }
}