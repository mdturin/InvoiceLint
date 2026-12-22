# ADR 0006: Limit `POST /validate` per client address with a token bucket, off by default

- Status: accepted, 22 Dec 2026

## Context

Issue #28: a validation is CPU work, so one client calling `POST /validate` in a loop can take the
whole server. A public instance (the hosted demo planned for v1) has to stay usable for everyone,
while people who run the API on their own network should notice no change.

## Decision

- **ASP.NET Core's own rate limiter**, no extra package. Only `POST /validate` has the policy, so
  `GET /health` is never limited. A request over the limit gets `429` problem details and
  `Retry-After` before its body is read; nothing is queued.
- **Token bucket, one token at a time.** A client may send `Burst` requests at once, then
  `PerMinute` a minute, with tokens added evenly (every 2 s with the defaults). A fixed window was
  the alternative: it lets a client send a full window at the end of one minute and another at the
  start of the next, and its `Retry-After` is the rest of the window instead of the wait for the
  next free request.
- **Defaults: `Burst` 10, `PerMinute` 30.** Enough for a person or a small batch. A typical invoice
  takes about 3 ms and a comprehensive one about 22 ms ([benchmarks](../benchmarks.md)), so a client
  at the limit uses about 1 % of a core.
- **Off by default** (`InvoiceLint:RateLimit:Enabled`), so upgrading changes nothing. The settings
  are checked at startup even while the limit is off.
- **A client is its IP address.** An IPv4 address seen through an IPv6 socket counts as the IPv4
  address. IPv6 addresses count per /64, because one customer usually gets at least a /64 and could
  use a new address for every request. Requests without an address (a Unix socket) share one bucket,
  unless `TrustedProxies` is set: then `X-Forwarded-For` counts, since such a proxy is on the same machine.
- **Before the API key check (#29).** Requests with a wrong key count too, so guessing keys is limited.
  The price: a client with a valid key is limited as well when someone at the same address guesses.
- **`X-Forwarded-For` only from `TrustedProxies`** (addresses or CIDR networks). The list is read
  from the right and stops at the first address that is not a trusted proxy, so entries a client
  adds itself are ignored, also behind two proxies. ASP.NET Core trusts loopback by default and
  trusts everyone when its lists are empty; both are avoided.
- **Settings that would fail silently stop the app at startup:** an address .NET would read as another
  one (`10`, `010.0.0.5`), `TrustedProxies` set as one value instead of a list, and the limit together
  with `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, which believes `X-Forwarded-For` from anyone.

## Consequences

- **The limit counts requests, not CPU time.** Large invoices cost far more: on the benchmark
  machine a 1 MB invoice took about 0.5 s and a 10 MB one 6 to 9 s (KoSIT `01.01a` with its first
  line repeated, sent to a warm server with curl, 22 Dec 2026). So 30 invoices a minute at the
  default `MaxInputBytes` (10 MiB) can keep about four cores busy, and a burst runs ten at once. A
  public instance should also lower `MaxInputBytes`; with 1 MiB the same client uses about a
  quarter of a core.
- Behind a proxy that is not in `TrustedProxies`, all clients share the proxy's bucket. That is
  too strict rather than too open, and shows up as 429 for everyone.
- Clients behind one NAT address share a limit, and an attacker with many addresses (or an IPv6
  block larger than a /64) is not stopped. That needs a gateway or a CDN. The buckets themselves stay
  cheap: about 300 bytes each, and the framework drops one about 10 s after it is full again
  (measured with 100,000 addresses).
- Each instance counts for itself; there is no shared limit across instances.
