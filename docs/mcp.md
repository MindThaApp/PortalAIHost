# MCP server for Portal AI Host

`portal-ai-host-mcp` lets MCP clients (Claude Desktop, Cursor and others) use the models on this PC through Portal AI
Host. It speaks MCP over stdio (JSON-RPC 2.0, one message per line, protocol version `2025-06-18`, tools capability only)
and is a client of the Host's local API on `127.0.0.1`.

## Set up

1. In Portal AI Host, switch on **Tool access** and create a tool token. The token is shown once. Give it the `chat` and
   `embeddings` scopes (`list_models` needs no scope).
2. Put the token in the environment of the program that starts the server. The server never creates tokens and never
   uses the Host's control pipe.
3. Add the server to the client's configuration.

Claude Desktop (`claude_desktop_config.json`) and Cursor (`mcp.json`) use the same shape:

```json
{
  "mcpServers": {
    "portal-ai-host": {
      "command": "C:\Path\To\portal-ai-host-mcp.exe",
      "env": { "PORTAL_AI_HOST_TOOL_TOKEN": "pah_..." }
    }
  }
}
```

| Variable | Meaning |
|---|---|
| `PORTAL_AI_HOST_TOOL_TOKEN` | Required. The tool token. Without it the server prints a message on stderr and exits with code 2. |
| `PORTAL_AI_HOST_URL` | Optional. Address of the Host, for example `http://127.0.0.1:41870/`. Only loopback addresses are accepted. Without it the Host's discovery file and then the default port are tried. |

The Host sees this caller as the app name `mcp` (the request's `User-Agent`), with the limits of the token.

## Tools

| Tool | What it does |
|---|---|
| `list_models` | `GET /v1/models`. Returns `id`, `kind` and `fits_this_pc` for each model. |
| `chat` | `POST /v1/chat/completions`, not streamed. Arguments: `model` (optional), `prompt` or `messages` (`system`, `user`, `assistant`), `max_tokens`, `temperature`. Returns the answer as text. If a model asks for tool calls they are returned as JSON text and are never run. |
| `embed` | `POST /v1/embeddings`. Arguments: `model`, `input` (a string or an array), `include_vectors`. Returns the number of dimensions; the vectors only when `include_vectors` is true and there are at most 8 inputs. |

## Limits

- One request line is at most 1 MB; a longer line is refused (`-32600`) and the next line is read normally.
- `chat`: at most 64 messages, `max_tokens` at most 8192. `embed`: at most 64 inputs.
- Each call to the Host times out after 120 seconds. Replies from the Host are read up to 8 MB.
- Every tool result is at most 256 KB of text; longer text is cut and marked.
- stdout carries only JSON-RPC. Logs go to stderr.
- Errors from the Host come back as tool results with `isError: true`, showing the Host's error code and message. Unknown
  methods answer `-32601`, broken JSON `-32700`, an unknown tool `-32602`.
- The Host's reply is treated as untrusted text: it is never run, and the server never runs tools.
