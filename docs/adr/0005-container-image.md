# ADR 0005: Build the API container image with the .NET SDK, on a chiseled base with ICU

- Status: accepted, 19 Dec 2026

## Context

Issue #6: anyone should be able to try InvoiceLint with one command, and a hosted demo needs an
image to deploy. The image runs the HTTP API (`src/InvoiceLint.Api`) and must be small, run as a
non-root user, and be published to GitHub Container Registry on a version tag.

## Decision

- **SDK container support, no Dockerfile.** `dotnet publish src/InvoiceLint.Api
  -t:PublishContainer` builds the image; the settings live in the API's csproj. It needs no
  Docker to build (only to run), reuses the normal publish output, and picks the matching
  `mcr.microsoft.com/dotnet/aspnet:10.0` base image itself, so a .NET upgrade does not also
  mean a Dockerfile upgrade. It runs as the base image's non-root `app` user (UID 1654) and
  listens on port 8080, both by default.
- **Base `noble-chiseled-extra`.** Chiseled Ubuntu images have no shell and no package manager.
  The plain `noble-chiseled` image (146 MB) needs `InvariantGlobalization`, and with it the API
  crashes at startup: SaxonCS asks for the `en` culture (`CultureNotFoundException`). The
  `-extra` variant has ICU and is 184 MB. Running the rules with real cultures also keeps the
  container identical to every other host.
- **Identical results checked.** All 135 corpus invoices sent to the container's `/validate` gave
  the same verdict, scenario, finding codes, severities and messages as the CLI on Windows.
- **Read-only root filesystem works with a tmpfs.** The rule pack is extracted on first start.
  In the image `LocalApplicationData` is empty, so `RulePack` falls back to `/tmp/InvoiceLint-app`;
  `--read-only` therefore needs `--tmpfs /tmp`. CI and release run the image that way.
- **No `HEALTHCHECK`.** A chiseled image has no `curl` or shell to run one. Orchestrators probe
  `GET /health`, which answers once the rules are compiled (about 5 s after start).
- **linux-x64 and linux-arm64.** The release publishes one image per architecture
  (`<version>-linux-x64`, `<version>-linux-arm64`) and joins them under `<version>` and `latest`
  with `docker buildx imagetools create`. The SDK's own multi-architecture publish
  (`ContainerRuntimeIdentifiers`) is not used: in SDK 10.0.401 it cuts every label value at the
  first `:`, so `org.opencontainers.image.source` became `https`. The same split is reported for
  environment variables in [dotnet/sdk#57146](https://github.com/dotnet/sdk/issues/57146).
- **Smoke test before anything points at an image.** `scripts/container-smoke.sh` waits for
  `/health`, then expects an accepted sample, a BR-DE-15 rejection and a 400 for non-XML. CI runs
  it on every pull request. The release pulls back each pushed architecture image (arm64 under
  QEMU) and runs it before `<version>` and `latest` are created; a prerelease tag such as
  `v0.2.0-rc1` gets `<version>` only, never `latest`.

## Consequences

- The image is published under `ghcr.io/mdturin/invoicelint` and labelled with
  `org.opencontainers.image.source`, which links the package to the repository.
- The first push creates the package. If GitHub makes it private, it has to be made public once
  in the package settings.
- The release job pushes the NuGet packages first and the image second; if the image job fails,
  re-run that job rather than the whole release.
- arm64 is tested only under emulation (Docker Desktop on 19 Dec 2026, QEMU in the release), not
  on arm64 hardware.
- A failed smoke test leaves the `<version>-linux-x64` / `-linux-arm64` tags in the registry, but
  `<version>` and `latest` are not touched.
