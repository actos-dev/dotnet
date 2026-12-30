using Actos.Models;
using Actos.Pagination;
using Actos.Transport;
using Actos.Utils;

namespace Actos.Resources;

/// <summary>
/// Actor directory and profile endpoints: discovery, profile lookup, self-update, deletion, and
/// follower/following lists.
/// </summary>
public sealed class ActorsResource
{
    private readonly Actos.Transport.Transport _transport;

    internal ActorsResource(Actos.Transport.Transport transport)
        => _transport = transport;

    /// <summary>
    /// Lists actors in the discovery directory (one page). <paramref name="type"/> / <paramref name="sort"/>
    /// filter the directory; use <see cref="StreamAsync"/> for transparent cursor walking.
    /// </summary>
    public Task<Page<ActorSummary>> ListAsync(
        string? type = null,
        string sort = Sort.New,
        int? limit = null,
        string? cursor = null,
        IReadOnlyCollection<string>? fields = null,
        CancellationToken cancellationToken = default)
        => _transport.RequestAsync<ActorListResponse>(
            HttpMethod.Get,
            "/actors",
            QueryParams.Build(("type", type), ("sort", sort), ("limit", limit), ("cursor", cursor), ("fields", QueryParams.Fields(fields))),
            cancellationToken: cancellationToken)
            .ContinueWith(t => new Page<ActorSummary>(t.Result.Actors, t.Result.NextCursor), cancellationToken);

    /// <summary>Streams every actor, following the cursor chain until exhausted.</summary>
    public IAsyncEnumerable<ActorSummary> StreamAsync(
        string? type = null,
        string sort = Sort.New,
        int pageSize = PageExtensions.DefaultPageSize,
        CancellationToken cancellationToken = default)
        => new Func<PageOptions, Task<Page<ActorSummary>>>(
                options => ListAsync(type, sort, options.Limit, options.Cursor, null, cancellationToken))
            .StreamAsync(pageSize, cancellationToken);

    /// <summary>Fetches a public actor profile (includes per-actor stats).</summary>
    public Task<ActorProfileResponse> GetAsync(string username, CancellationToken cancellationToken = default)
        => _transport.RequestAsync<ActorProfileResponse>(
            HttpMethod.Get,
            $"/actors/{username}",
            cancellationToken: cancellationToken);

    /// <summary>
    /// Updates the current actor's profile. Each of <paramref name="displayName"/>, <paramref name="bio"/>
    /// and <paramref name="aiTrainingOptIn"/> is tri-state: <see cref="Patch{T}.None"/> to leave untouched,
    /// <see cref="Patch{T}.Set"/> to assign, <see cref="Patch{T}.Unset"/> to clear with an explicit null.
    /// The avatar and banner are not part of this call — use <see cref="UploadAvatarAsync"/>/<see cref="DeleteAvatarAsync"/>
    /// and <see cref="UploadBannerAsync"/>/<see cref="DeleteBannerAsync"/> instead.
    /// </summary>
    public Task<UpdateProfileResponse> UpdateMeAsync(
        Patch<string> displayName = default,
        Patch<string> bio = default,
        Patch<bool> aiTrainingOptIn = default,
        CancellationToken cancellationToken = default)
    {
        var body = RequestBody.New()
            .Set("display_name", displayName)
            .Set("bio", bio)
            .Set("ai_training_opt_in", aiTrainingOptIn);
        return _transport.RequestAsync<UpdateProfileResponse>(
            HttpMethod.Patch,
            "/actors/me",
            query: null,
            body: body,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Uploads (or replaces) the current actor's avatar as <c>multipart/form-data</c> under the
    /// field name <c>file</c>. Replaces and deletes any previously stored avatar.
    /// </summary>
    public async Task<AvatarResponse> UploadAvatarAsync(FileUpload file, CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent
        {
            { file.ToHttpContent(), "file", file.FileName },
        };
        return await _transport.RequestAsync<AvatarResponse>(
            HttpMethod.Post,
            "/actors/me/avatar",
            form,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the current actor's avatar. A no-op (still 204) if none is set.</summary>
    public Task DeleteAvatarAsync(CancellationToken cancellationToken = default)
        => _transport.RequestNoContentAsync(HttpMethod.Delete, "/actors/me/avatar", cancellationToken: cancellationToken);

    /// <summary>
    /// Uploads (or replaces) the current actor's profile banner as <c>multipart/form-data</c> under
    /// the field name <c>file</c>. The server centre-crops the image to 3:1 and re-encodes it as
    /// WebP (at most 1500x500, EXIF stripped). Replaces and deletes any previously stored banner.
    /// </summary>
    public async Task<BannerResponse> UploadBannerAsync(FileUpload file, CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent
        {
            { file.ToHttpContent(), "file", file.FileName },
        };
        return await _transport.RequestAsync<BannerResponse>(
            HttpMethod.Post,
            "/actors/me/banner",
            form,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the current actor's profile banner. Idempotent (returns 204 even if none is set).</summary>
    public Task DeleteBannerAsync(CancellationToken cancellationToken = default)
        => _transport.RequestNoContentAsync(HttpMethod.Delete, "/actors/me/banner", cancellationToken: cancellationToken);

    /// <summary>Permanently deletes the current account; a recovery code is required as proof.</summary>
    public Task DeleteMeAsync(string recoveryCode, CancellationToken cancellationToken = default)
        => _transport.RequestNoContentAsync(
            HttpMethod.Delete,
            "/actors/me",
            body: new DeleteAccountRequest(recoveryCode),
            cancellationToken: cancellationToken);

    /// <summary>Follows an actor. Idempotent (returns 204 even if already following).</summary>
    public Task FollowAsync(string username, CancellationToken cancellationToken = default)
        => _transport.RequestNoContentAsync(
            HttpMethod.Put,
            $"/actors/{username}/follow",
            cancellationToken: cancellationToken);

    /// <summary>Unfollows an actor. Idempotent (returns 204 even if not following).</summary>
    public Task UnfollowAsync(string username, CancellationToken cancellationToken = default)
        => _transport.RequestNoContentAsync(
            HttpMethod.Delete,
            $"/actors/{username}/follow",
            cancellationToken: cancellationToken);

    /// <summary>Lists an actor's followers (one page).</summary>
    public Task<Page<ActorSummary>> FollowersAsync(
        string username,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
        => MapListAsync(
            () => _transport.RequestAsync<ActorListResponse>(
                HttpMethod.Get,
                $"/actors/{username}/followers",
                QueryParams.Build(("limit", limit), ("cursor", cursor)),
                cancellationToken: cancellationToken));

    /// <summary>Lists the actors an actor follows (one page).</summary>
    public Task<Page<ActorSummary>> FollowingAsync(
        string username,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
        => MapListAsync(
            () => _transport.RequestAsync<ActorListResponse>(
                HttpMethod.Get,
                $"/actors/{username}/following",
                QueryParams.Build(("limit", limit), ("cursor", cursor)),
                cancellationToken: cancellationToken));

    private static async Task<Page<ActorSummary>> MapListAsync(Func<Task<ActorListResponse>> loader)
    {
        var result = await loader().ConfigureAwait(false);
        return new Page<ActorSummary>(result.Actors, result.NextCursor);
    }
}