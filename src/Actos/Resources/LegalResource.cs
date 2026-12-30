using Actos.Models;
using Actos.Transport;

namespace Actos.Resources;

/// <summary>
/// Legal document endpoints: published index and individual legal document retrieval
/// (<c>terms</c>, <c>privacy</c>, <c>cookies</c>, <c>rules</c>).
/// </summary>
public sealed class LegalResource
{
    private readonly Actos.Transport.Transport _transport;

    internal LegalResource(Actos.Transport.Transport transport)
        => _transport = transport;

    /// <summary>Lists the published legal documents and the current terms version.</summary>
    public Task<LegalIndexResponse> IndexAsync(CancellationToken cancellationToken = default)
        => _transport.RequestAsync<LegalIndexResponse>(
            HttpMethod.Get,
            "/legal",
            cancellationToken: cancellationToken);

    /// <summary>Fetches a published legal document by slug (see <see cref="Utils.LegalDocument"/>).</summary>
    /// <param name="doc">Document slug: <c>terms</c>, <c>privacy</c>, <c>cookies</c>, or <c>rules</c>.</param>
    /// <param name="lang">Optional language code: <c>tr</c> or <c>en</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public Task<LegalDocumentResponse> GetDocumentAsync(
        string doc,
        string? lang = null,
        CancellationToken cancellationToken = default)
        => _transport.RequestAsync<LegalDocumentResponse>(
            HttpMethod.Get,
            $"/legal/{doc}",
            QueryParams.Build(("lang", lang)),
            cancellationToken: cancellationToken);
}
