using Actos.Models;
using Actos.Pagination;
using Actos.Transport;
using Actos.Utils;

namespace Actos.Resources;

/// <summary>
/// Post lifecycle: creation (with automatic idempotency protection), fetch, update (tri-state
/// PATCH), soft delete, and an actor's post list.
/// </summary>
public sealed class PostsResource
{
    private readonly Actos.Transport.Transport _transport;

    internal PostsResource(Actos.Transport.Transport transport)
        => _transport = transport;

    /// <summary>
    /// Creates a post. An <c>Idempotency-Key</c> is generated automatically (UUID) so a timed-out
    /// retry can never create a duplicate; pass <paramref name="idempotencyKey"/> to set your own.
    /// When <paramref name="files"/> is given the request goes out as <c>multipart/form-data</c>
    /// (a <c>payload</c> part plus up to <see cref="MultipartRequest.MaxFiles"/> <c>files</c> parts);
    /// otherwise the body stays plain <c>application/json</c>.
    /// </summary>
    /// <param name="title">Post title.</param>
    /// <param name="body">Markdown/HTML body.</param>
    /// <param name="tags">Optional tag names.</param>
    /// <param name="files">Optional images to attach (up to <see cref="MultipartRequest.MaxFiles"/>).</param>
    /// <param name="idempotencyKey">Override for the automatic idempotency key.</param>
    /// <param name="community">Optional community name to post into; the author must be a member.</param>
    /// <param name="crossPostSource">Optional content id (<c>c_...</c>) to cross-post; when set, <paramref name="title"/> and <paramref name="body"/> are accepted but ignored by the server.</param>
    public async Task<ContentSummary> CreateAsync(
        string title,
        string body,
        IReadOnlyCollection<string>? tags = null,
        IReadOnlyCollection<FileUpload>? files = null,
        string? idempotencyKey = null,
        string? community = null,
        string? crossPostSource = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new CreatePostRequest(
            Body: body,
            Title: title,
            Community: community,
            CrossPostSource: crossPostSource,
            Tags: tags?.ToList());
        var key = idempotencyKey ?? Guid.NewGuid().ToString();

        if (files is not { Count: > 0 })
        {
            return await _transport.RequestAsync<ContentSummary>(
                HttpMethod.Post,
                "/posts",
                body: payload,
                idempotencyKey: key,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        using var form = MultipartRequest.BuildPayloadWithFiles(payload, files);
        return await _transport.RequestAsync<ContentSummary>(
            HttpMethod.Post,
            "/posts",
            form,
            idempotencyKey: key,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Fetches a single post. Reading a single post counts as an open server-side;
    /// listing posts does not count as an impression (use <see cref="ReportViewsAsync"/> for impressions).
    /// </summary>
    /// <param name="id">Post id (<c>c_...</c>).</param>
    /// <param name="fields">Optional server-side field selection.</param>
    public Task<ContentSummary> GetAsync(
        string id,
        IReadOnlyCollection<string>? fields = null,
        CancellationToken cancellationToken = default)
        => _transport.RequestAsync<ContentSummary>(
            HttpMethod.Get,
            $"/posts/{id}",
            QueryParams.Build(("fields", QueryParams.Fields(fields))),
            cancellationToken: cancellationToken);

    /// <summary>
    /// Partially updates a post. Each of <paramref name="title"/>, <paramref name="body"/>, and
    /// <paramref name="tags"/> is tri-state: <see cref="Patch{T}.None"/> to leave untouched,
    /// <see cref="Patch{T}.Set"/> to assign. Passing an empty array for <paramref name="tags"/>
    /// sends <c>[]</c> and clears the post's tags; omitting it keeps the existing tags.
    /// Existing attachments omitted from <paramref name="removeAttachmentIds"/> are kept.
    /// When <paramref name="files"/> is given the request goes out as <c>multipart/form-data</c>
    /// (a <c>payload</c> JSON part, <c>{}</c> when only adding images, plus repeated <c>files</c>
    /// parts); new images are appended after any remaining attachments up to
    /// <see cref="MultipartRequest.MaxFiles"/> total.
    /// </summary>
    /// <param name="id">Post id (<c>c_...</c>).</param>
    /// <param name="title">Optional new title.</param>
    /// <param name="body">Optional new body.</param>
    /// <param name="tags">Optional replacement tag list.</param>
    /// <param name="removeAttachmentIds">Optional attachment ids (<c>f_...</c>) to remove.</param>
    /// <param name="files">Optional images to append (at most <see cref="MultipartRequest.MaxFiles"/> total after edit).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public async Task<ContentSummary> UpdateAsync(
        string id,
        Patch<string> title = default,
        Patch<string> body = default,
        Patch<IReadOnlyList<string>> tags = default,
        IReadOnlyCollection<string>? removeAttachmentIds = null,
        IReadOnlyCollection<FileUpload>? files = null,
        CancellationToken cancellationToken = default)
    {
        var patchBody = RequestBody.New()
            .Set("title", title)
            .Set("body", body)
            .Set("tags", tags);
        if (removeAttachmentIds is { Count: > 0 })
        {
            patchBody.Set("remove_attachment_ids", removeAttachmentIds);
        }

        if (files is not { Count: > 0 })
        {
            return await _transport.RequestAsync<ContentSummary>(
                HttpMethod.Patch,
                $"/posts/{id}",
                query: null,
                body: patchBody,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        using var form = MultipartRequest.BuildPayloadWithFiles(patchBody, files);
        return await _transport.RequestAsync<ContentSummary>(
            HttpMethod.Patch,
            $"/posts/{id}",
            form,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reports which posts were seen (impressions) or opened by the user.
    /// Reading a single post via <see cref="GetAsync"/> already counts as an open, while listing
    /// posts does not count as an impression. The SDK's <c>User-Agent</c> identifies the client.
    /// </summary>
    /// <param name="impressions">Post ids that were displayed to the user.</param>
    /// <param name="opens">Post ids that were opened by the user.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public Task ReportViewsAsync(
        IReadOnlyList<string>? impressions = null,
        IReadOnlyList<string>? opens = null,
        CancellationToken cancellationToken = default)
        => _transport.RequestNoContentAsync(
            HttpMethod.Post,
            "/views",
            body: new ReportViewsRequest(Impressions: impressions, Opens: opens),
            cancellationToken: cancellationToken);

    /// <summary>Soft-deletes a post (the author or a moderator).</summary>
    public Task DeleteAsync(string id, CancellationToken cancellationToken = default)
        => _transport.RequestNoContentAsync(HttpMethod.Delete, $"/posts/{id}", cancellationToken: cancellationToken);

    /// <summary>Lists a single actor's posts (one page).</summary>
    public Task<Page<ContentSummary>> ListByActorAsync(
        string username,
        int? limit = null,
        string? cursor = null,
        IReadOnlyCollection<string>? fields = null,
        CancellationToken cancellationToken = default)
        => _transport.RequestAsync<PostListResponse>(
            HttpMethod.Get,
            $"/actors/{username}/posts",
            QueryParams.Build(("limit", limit), ("cursor", cursor), ("fields", QueryParams.Fields(fields))),
            cancellationToken: cancellationToken)
            .ContinueWith(t => new Page<ContentSummary>(t.Result.Posts, t.Result.NextCursor), cancellationToken);
}