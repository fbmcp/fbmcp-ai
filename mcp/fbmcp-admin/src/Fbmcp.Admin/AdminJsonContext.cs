// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Fbmcp.Admin.Api;
using Fbmcp.Admin.Auth;

namespace Fbmcp.Admin;

/// <summary>JSON for Keycloak's token answers and the problems fbmcp-c and fbmcp-assist answer with. Web defaults.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(TokenError))]
[JsonSerializable(typeof(ProblemDto))]
[JsonSerializable(typeof(JsonNode))]
internal sealed partial class AdminJsonContext : JsonSerializerContext;
