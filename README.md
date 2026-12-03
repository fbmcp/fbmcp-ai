# fbmcp-ai

AI access to the fbmcp system.

## MCP servers (`mcp/`)

| Server | What it answers | Runs beside |
|---|---|---|
| [fbmcp-query](mcp/fbmcp-query) | Questions about what fbmcp found, for example "errors per terminal last week". Read-only, as the signed-in user. | fbmcp-c |
