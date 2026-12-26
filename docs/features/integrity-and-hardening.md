# Integrity Verification and Release Hardening

All eight .NET executables in `fbmcp-ai` (`fbmcp-assist`, `fbmcp-query`, `fbmcp-admin`, `fbmcp-houses-mcp`, `fbme-mcp`, `fbmp-mcp`, `fbmdr-mcp`, `fbmcp-w-mcp`) share a build-time hardening pipeline and runtime Ed25519 startup integrity check.

## 1. Runtime Verification (`shared/StartupIntegrity.cs`)

Each `.csproj` compiles `shared/StartupIntegrity.cs` directly and embeds three `AssemblyMetadata` attributes at build time:
- `FbmcpIntegrityEnforce` (`true` in release publish builds, `false` by default in local dev)
- `FbmcpIntegrityKeyId` (signing key ID, e.g. `ci-2026-01`)
- `FbmcpIntegrityPublicKeyHex` (64-character hex-encoded 32-byte Ed25519 public key)

At process start, `StartupIntegrity.VerifyOnStartup(productName)` runs:
1. **Ed25519 cryptographic self-test**: Verifies a built-in RFC 8032 test vector (positive check) and a 1-bit flipped signature (negative check) using the managed `Ed25519Verifier` implementation.
2. **Manifest presence check**: Looks for `integrity.json` in `AppContext.BaseDirectory`. If missing and `FbmcpIntegrityEnforce=true`, throws `InvalidOperationException` and aborts startup. If missing and not enforced, returns.
3. **Envelope and signature check**: Parses `integrity.json` (`{ "token": "FBMINT1.<payload_b64u>.<sig_b64u>", "kid": "..." }`), checks `kid` against the pinned `FbmcpIntegrityKeyId`, and verifies the 64-byte Ed25519 signature over `FBMINT1.<payload_b64u>` against the pinned `FbmcpIntegrityPublicKeyHex`.
4. **Payload and file hash verification**: Validates `v == 1`, `product == expectedProduct`, and `payload.kid == envelope.kid`. Rejects rooted or `..` paths, then verifies every listed file's byte length and SHA-512 digest in constant time (`CryptographicOperations.FixedTimeEquals`).
5. **Protected IL method-body verification**: For each entry in `payload.ilHashes` (`<dll>|<FullType>::<Method>`), opens the PE image with `PEReader`/`MetadataReader`, extracts the method's raw IL bytes, and verifies its SHA-512 hex digest.

Both `StartupIntegrity.VerifyOnStartup` and `Ed25519Verifier.Verify` carry `[Obfuscation(Exclude = true, Feature = "renaming")]` so their names remain intact for IL hash lookup.

## 2. IL Obfuscation and Method Hashing (`tools/IlHardenTool`)

`IlHardenTool` is a .NET 10 CLI tool using `Mono.Cecil` with two modes:

### `--obfuscate <publishDir> --assembly <dllName> [--seed <int>]`
Implemented in `IlObfuscator.cs`:
- Targets types in `Fbmcp.*` namespaces (excluding `Fbmcp.Internal.*` and types marked `[Obfuscation(Exclude = true)]`).
- Extracts non-empty `ldstr` string literals into a single XOR-encoded byte blob (`utf8[i] ^ ((i * 73 + offset + key) & 0xff)`), injects a static decoder `Fbmcp.Internal._S.D(int offset, int length)` backed by a static `HasFieldRVA` struct initialized via `RuntimeHelpers.InitializeArray`, and rewrites `ldstr` instructions to call `D(offset, length)`.
- Renames private non-special, non-compiler-generated, non-excluded fields (`_f<hex>`) and non-virtual, non-constructor, non-P/Invoke, non-module-initializer private methods (`_m<hex>`).
- Writes the assembly without debug symbols (`WriteSymbols = false`).

### `--il-hashes <publishDir> --assembly <dllName>`
Implemented in `IlHashReader.cs`:
- Reads the post-obfuscation PE image and outputs a JSON object mapping `<dll>|Fbmcp.Integrity.StartupIntegrity::VerifyOnStartup` and `<dll>|Fbmcp.Integrity.Ed25519Verifier::Verify` to the lowercase SHA-512 hex digest of their IL bytes.

## 3. Release Packaging Scripts (`scripts/`)

### `scripts/harden.mjs`
Executed during CI release builds (`.github/workflows/ci.yml`) with `INTEGRITY_SIGNING_KEY` (PEM PKCS#8, 64-hex raw key, base64url, or base64 Ed25519 private key) and optional `INTEGRITY_KEY_ID` (default `ci-2026-01`):
- `--print-pubkey`: Prints `{ "kid", "publicKeyHex" }` so `dotnet publish` can embed the matching public key before hardening.
- `--dir <publishDir> --product <name> --assembly <dllName> [--version <ver>]`:
  1. Removes `.pdb`, `.dbg`, and `.dSYM` debug artifacts.
  2. Builds (if needed) and runs `IlHardenTool --obfuscate` and `--il-hashes`.
  3. Computes SHA-512 (base64url) and byte sizes for all files in the publish directory except `integrity.json`, `LICENSE`, `README.md`, and `appsettings*.json`.
  4. Signs `FBMINT1.<payloadB64>` with Ed25519 and writes `integrity.json`.

### `scripts/verify-dist.mjs`
Runs immediately after `harden.mjs` in CI (`--dir <publishDir> --product <name>`):
- Fails if any `.pdb`, `.dbg`, or `.dSYM` artifact remains.
- Verifies `FBMINT1` format, `v == 1`, `product`, Ed25519 signature, non-empty `files` and `ilHashes`, and SHA-512 + size for every listed file.
- Performs a negative tamper check by flipping a byte in the signature and asserting verification fails.
