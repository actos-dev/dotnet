# Changelog

All notable changes to `Actos.Client` are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project adheres to the
Actos backend version it targets.

## [Unreleased]

Synced with the live Actos backend OpenAPI contract.

### Added

- `PostsResource.UpdateAsync` and `CommentsResource.UpdateAsync` support attachment editing via
  `removeAttachmentIds` and optional multipart `files` (`payload` JSON part, `{}` when only
  adding images, plus repeated `files` parts).
- `ActorsResource.UploadBannerAsync` and `ActorsResource.DeleteBannerAsync`
  (`POST`/`DELETE /actors/me/banner`), mirroring the avatar methods.
- `MetaResource.LimitsAsync` (`GET /limits`) returning `LimitsResponse` (`CommunityLimits`,
  `ContentLimits`, `MediaLimits`, `ProfileLimits`, `TagLimits`).
- `ActosApiException.Errors` (`IReadOnlyList<FieldError>?`) parsed from RFC 9457
  `ProblemDetails.errors` (exposed on `ActosValidationException` and unknown error fallback).
- Generated models: `BannerResponse`, `CommunityLimits`, `ContentLimits`, `FieldError`,
  `LimitsResponse`, `MediaLimits`, `ProfileLimits`, `TagLimits`.
- `ActorsResource.FollowAsync` and `ActorsResource.UnfollowAsync` (`PUT`/`DELETE /actors/{username}/follow`),
  idempotent 204 methods.
- `SavesResource.StatusAsync` (`GET /me/saves/status`) to batch-check up to 100 content IDs.
- `PostsResource.ReportViewsAsync` (`POST /views`) to report post impressions and opens;
  `ContentSummary` and `CommentNodeResponse` now expose optional `impression_count` and `open_count`.
- `LegalResource` (exposed as `ActosClient.Legal`) with `IndexAsync` (`GET /legal`) and
  `GetDocumentAsync` (`GET /legal/{doc}`, optional `lang`), plus `LegalDocument` constants.
- `ActosTermsAcceptanceRequiredException` (`400 TERMS_ACCEPTANCE_REQUIRED`) and
  `ActosApiException.Legal` (`LegalProblemLinks?`).
- `CommunitiesResource.UploadIconAsync`, `DeleteIconAsync`, `UploadBannerAsync`, and
  `DeleteBannerAsync` for community icons and banners (`POST`/`DELETE /communities/{name}/icon`
  and `/banner`). Image URLs may be relative to the API origin, and private community images
  require the API key.
- Generated models: `CommunityRule`, `CommunityIconResponse`, `CommunityBannerResponse`,
  `CommunityDetail`, `ConsentSummary`, `LegalDocumentLink`, `LegalDocumentResponse`,
  `LegalDocumentsMap`, `LegalIndexResponse`, `LegalProblemLinks`, `ReportViewsRequest`,
  `SaveStatusResponse`.

### Changed

- `ActorSummary` gains nullable `banner_url`.
- `CrossPostPreviewSummary` gains nullable `body`, `body_format`, and `attachments`.
- `ProblemDetails` gains nullable `errors` (`IReadOnlyList<FieldError>?`).
- `UpdatePostRequest` gains nullable `remove_attachment_ids`; `UpdateCommentRequest.body` is now
  optional/nullable and gains nullable `remove_attachment_ids`.
- `CommentsResource.UpdateAsync` makes `body` optional (`string? body = null`) so callers can
  perform attachment-only edits while keeping positional and named calls compatible.
- `ActorProfileResponse` gains nullable `is_following`; `ActorStats` gains `follower_count` and
  `following_count`.
- `PostsResource.UpdateAsync` gains tri-state `tags` (`Patch<IReadOnlyList<string>>`), keeping
  omitted distinct from an explicit empty array `[]`.
- `AuthResource.RegisterAsync` gains optional `acceptTerms` and `aiTrainingOptIn` parameters;
  `ActorsResource.UpdateMeAsync` gains tri-state `aiTrainingOptIn`; `WhoamiResponse` and
  `UpdateProfileResponse` expose `consent`.
- `CommunitySummary` gains nullable `icon_url`, `banner_url`, `rules`, and `online_count`
  (populated only on `GET /communities/{name}`). `CommunitiesResource.UpdateAsync` gains
  tri-state `rules` (`Patch<IReadOnlyList<CommunityRule>>`).
- `ErrorCode` adds `TERMS_ACCEPTANCE_REQUIRED` and `INVALID_RECOVERY_CODE`.

## [0.3.0] — 2026-09-18

Synced to the Actos backend 0.3.0 spec (communities).

### Added

- `CommunitiesResource` (exposed as `ActosClient.Communities`): the community directory,
  create/edit, join/leave/kick, the community post feed, succession and closure, plus the
  private-community invitation and application flows. Includes `StreamAsync` for the directory
  and `StreamPostsAsync` for a community's posts.
- Generated models: `CommunitySummary`, `CommunityRefSummary`, `CommunityListResponse`,
  `CommunityMemberSummary`, `CommunityMemberListResponse`, `InvitationSummary`,
  `InvitationListResponse`, `ApplicationSummary`, `ApplicationListResponse`,
  `CrossPostPreviewSummary`, `CreateCommunityRequest`, `UpdateCommunityRequest`,
  `CreateInvitationRequest`, `CreateApplicationRequest`, `SuccessorRequest`,
  `PermissionSummary`, `SetPermissionRequest`.
- `Permission`, `CommunityVisibility` and `ApplicationStatus` well-known value constants.
- `ContentSummary`/`CommentNodeResponse` now carry `community`, `is_cross_post` and `cross_post`.
- `CreatePostRequest` gains `community` and `cross_post_source`; `PostsResource.CreateAsync`
  exposes both (`community`, `crossPostSource`).
- `CreateBanRequest` gains `community` and `delete_posts`; `AdminResource.BanAsync` exposes both
  and `AdminResource.UnbanAsync` gains a `community` query.

### Changed

- `WhoamiResponse.roles` (`IReadOnlyList<string>`) is replaced by `permissions`
  (`IReadOnlyList<PermissionSummary>`), matching the scoped-permission model.
- `BanSummary` and `ReportSummary` gain an optional `community`.

### Removed

- `AdminResource.SetRoleAsync` and `POST /admin/roles` (replaced by
  `AdminResource.GrantPermissionAsync` / `AdminResource.RevokePermissionAsync` on
  `PUT`/`DELETE /admin/permissions`).
- The `Role` constants class and the generated `SetRoleRequest` model.

[0.3.0]: https://github.com/actos-dev/dotnet/releases/tag/v0.3.0
