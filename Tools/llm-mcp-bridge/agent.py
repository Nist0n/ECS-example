#!/usr/bin/env python3
"""
Local LLM agent bridge: llama.cpp (OpenAI-compatible API) <-> realvirtual Unity MCP server.

Architecture:

    you  ->  this script  ->  llama-server  (http://127.0.0.1:9931/v1)
                  |
                  +--> MCP stdio --> unity_mcp_server.py --> WebSocket 18711 --> Unity Editor

The script is a minimal MCP *client* + tool-calling loop:
  1. starts the Unity MCP server (stdio) and asks it for the tool list;
  2. converts those tools to the OpenAI "tools" format;
  3. sends your message to llama-server together with the tool schemas;
  4. if the model answers with tool_calls, executes them through MCP and
     feeds the results back, repeating until the model produces a text answer.
"""

from __future__ import annotations

import argparse
import asyncio
import base64
import json
import os
import sys
import time
from pathlib import Path

import httpx
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

# --------------------------------------------------------------------------- #
# Paths (override any of them from the command line)
# --------------------------------------------------------------------------- #

ROOT = Path(__file__).resolve().parents[2]
DEFAULT_SERVER_DIR = ROOT / "Assets" / "StreamingAssets" / "realvirtual-MCP"

DEFAULT_SYSTEM_PROMPT = """You are an AI assistant controlling the Unity Editor through the\
 realvirtual Unity MCP tools. You can inspect and modify the currently open Unity project.

Rules:
- Always prefer reading the current state (scene_hierarchy, scene_find, component_get, ...)
  before changing anything.
- Use exact GameObject hierarchy paths as returned by the tools, e.g. "Robot/Axis1/PickPos".
- Call one tool at a time and check its result before the next call.
- If a tool returns an error, explain it briefly and try an alternative approach.
- Never invent tool names or arguments; use only the tools that are provided.
- Answer the user in the same language the user writes in.
"""


# --------------------------------------------------------------------------- #
# Tool schema conversion
# --------------------------------------------------------------------------- #

def normalize_schema(schema: dict | None) -> dict:
    """Make a JSON schema acceptable for OpenAI-style `function.parameters`."""
    if not isinstance(schema, dict) or not schema:
        return {"type": "object", "properties": {}}
    # deep copy so we never mutate MCP objects
    s = json.loads(json.dumps(schema))
    s.setdefault("type", "object")
    s.setdefault("properties", {})
    return s


def load_schema_cache(server_dir: Path) -> dict[str, dict]:
    """Real Unity tool schemas (the MCP layer hides them behind a `kwargs` string)."""
    cache = Path(server_dir) / "tool_schema_cache.json"
    if not cache.exists():
        return {}
    try:
        data = json.loads(cache.read_text(encoding="utf-8"))
    except Exception:
        return {}
    return {
        t.get("name"): t.get("inputSchema") or {}
        for t in data.get("tools", [])
        if t.get("name")
    }


def is_kwargs_wrapper(schema: dict) -> bool:
    """Unity tools are registered on the MCP side as handler(**kwargs).

    FastMCP therefore advertises a single `kwargs` string parameter and the
    server unwraps it back into a JSON object. Detect that shape.
    """
    props = (schema or {}).get("properties") or {}
    return list(props.keys()) == ["kwargs"]


def to_openai_tools(mcp_tools, real_schemas: dict[str, dict], verbose: bool = False):
    """Return (openai_tools, names_that_need_kwargs_wrapping)."""
    out: list[dict] = []
    wrapped: set[str] = set()
    missing: list[str] = []

    for t in mcp_tools:
        mcp_schema = getattr(t, "inputSchema", None) or getattr(t, "input_schema", None) or {}
        real_schema = real_schemas.get(t.name)

        if real_schema:
            schema = normalize_schema(real_schema)
            wrapped.add(t.name)          # arguments must be packed into {"kwargs": "..."}
        else:
            schema = normalize_schema(mcp_schema)
            if is_kwargs_wrapper(mcp_schema):
                wrapped.add(t.name)      # e.g. web_* tools: expose the raw kwargs string
            if not real_schema and not is_kwargs_wrapper(mcp_schema):
                missing.append(t.name)

        out.append(
            {
                "type": "function",
                "function": {
                    "name": t.name,
                    "description": (t.description or "").strip()[:2000],
                    "parameters": schema,
                },
            }
        )

    if verbose and missing:
        print(f"[schema] no cached schema for: {', '.join(missing)}", file=sys.stderr)
    return out, wrapped


# --------------------------------------------------------------------------- #
# MCP result -> plain text fed back to the model
# --------------------------------------------------------------------------- #

def block_to_text(block, image_dir: Path | None, counter: list[int]) -> str:
    btype = getattr(block, "type", None)
    if btype == "text":
        return block.text
    if btype == "image" and image_dir is not None:
        try:
            data = base64.b64decode(block.data)
            ext = {
                "image/png": ".png",
                "image/jpeg": ".jpg",
                "image/webp": ".webp",
            }.get(getattr(block, "mimeType", ""), ".png")
            counter[0] += 1
            path = image_dir / f"tool_image_{counter[0]:03d}{ext}"
            path.write_bytes(data)
            return f"[image saved to {path}]"
        except Exception as exc:  # pragma: no cover - defensive
            return f"[image could not be saved: {exc}]"
    if btype == "image":
        return f"[image omitted, mime={getattr(block, 'mimeType', '?')}]"
    return str(block)


async def call_tool(session: ClientSession, name: str, arguments: dict,
                    image_dir: Path | None, counter: list[int],
                    wrap_kwargs: bool) -> str:
    payload = (
        {"kwargs": json.dumps(arguments or {}, ensure_ascii=False)}
        if wrap_kwargs
        else (arguments or {})
    )
    try:
        result = await session.call_tool(name, payload)
    except Exception as exc:
        return f"ERROR: tool call failed: {exc}"

    text = "\n".join(
        block_to_text(b, image_dir, counter) for b in (result.content or [])
    ).strip()
    if not text:
        text = "(tool returned no output)"
    if getattr(result, "isError", False):
        text = "ERROR: " + text
    return text


# --------------------------------------------------------------------------- #
# llama.cpp client
# --------------------------------------------------------------------------- #

class LlamaClient:
    def __init__(self, base_url: str, model: str | None, temperature: float,
                 max_tokens: int, no_thinking: bool):
        self.base_url = base_url.rstrip("/")
        self.model = model
        self.temperature = temperature
        self.max_tokens = max_tokens
        self.no_thinking = no_thinking
        # local generation can be slow -> generous timeout
        self.http = httpx.Client(timeout=httpx.Timeout(600.0, connect=10.0))

    def resolve_model(self) -> str:
        if self.model:
            return self.model
        r = self.http.get(f"{self.base_url}/models")
        r.raise_for_status()
        data = r.json()
        items = data.get("data") or data.get("models") or []
        if not items:
            raise RuntimeError("llama-server returned an empty model list")
        self.model = items[0].get("id") or items[0].get("model")
        return self.model

    def chat(self, messages: list[dict], tools: list[dict] | None) -> dict:
        payload = {
            "model": self.resolve_model(),
            "messages": messages,
            "temperature": self.temperature,
            "max_tokens": self.max_tokens,
        }
        if tools:
            payload["tools"] = tools
            payload["tool_choice"] = "auto"
        if self.no_thinking:
            # gemma / qwen style switch; ignored by templates that don't use it
            payload["chat_template_kwargs"] = {"enable_thinking": False}

        r = self.http.post(f"{self.base_url}/chat/completions", json=payload)
        if r.status_code >= 400:
            raise RuntimeError(f"llama-server HTTP {r.status_code}: {r.text[:800]}")
        return r.json()

    def close(self):
        self.http.close()


# --------------------------------------------------------------------------- #
# Agent turn
# --------------------------------------------------------------------------- #

async def run_turn(session: ClientSession, tools_openai: list[dict],
                   wrapped: set[str],
                   messages: list[dict], llm: LlamaClient, args) -> None:
    image_dir = Path(args.save_images) if args.save_images else None
    if image_dir:
        image_dir.mkdir(parents=True, exist_ok=True)
    counter = [0]

    for step in range(1, args.max_steps + 1):
        if args.verbose:
            print(f"[step {step}] asking {llm.model} ...", file=sys.stderr)

        t0 = time.time()
        try:
            response = llm.chat(messages, tools_openai)
        except Exception as exc:
            print(f"\n[llama-server error] {exc}\n", file=sys.stderr)
            return

        choice = response["choices"][0]
        msg = choice.get("message") or {}
        usage = response.get("usage") or {}
        if args.verbose:
            print(
                f"[step {step}] {time.time() - t0:.1f}s, "
                f"prompt={usage.get('prompt_tokens')} "
                f"completion={usage.get('completion_tokens')}",
                file=sys.stderr,
            )

        reasoning = msg.get("reasoning_content") or msg.get("reasoning")
        if reasoning and args.show_reasoning:
            print(f"\n--- thinking ---\n{reasoning.strip()}\n----------------\n")

        tool_calls = msg.get("tool_calls") or []
        if not tool_calls:
            text = (msg.get("content") or "").strip()
            print(text if text else "(empty response)")
            messages.append({"role": "assistant", "content": text})
            return

        # keep the assistant turn (with tool calls) in the history
        assistant_msg = {
            "role": "assistant",
            "content": msg.get("content") or "",
            "tool_calls": tool_calls,
        }
        messages.append(assistant_msg)

        for tc in tool_calls:
            fn = tc.get("function") or {}
            name = fn.get("name") or ""
            raw_args = fn.get("arguments") or "{}"
            tc_id = tc.get("id") or f"call_{step}_{name}"

            try:
                arguments = json.loads(raw_args) if isinstance(raw_args, str) else raw_args
                if not isinstance(arguments, dict):
                    raise ValueError("arguments must be a JSON object")
            except Exception as exc:
                output = f"ERROR: invalid JSON arguments ({exc}). Raw: {raw_args[:300]}"
                print(f"\n[tool] {name} -> invalid arguments", file=sys.stderr)
            else:
                print(f"\n[tool] {name}({json.dumps(arguments, ensure_ascii=False)})")
                output = await call_tool(
                    session, name, arguments, image_dir, counter, name in wrapped
                )
                preview = output if len(output) <= 1500 else output[:1500] + " …(truncated)"
                print(preview)
                if args.verbose and len(output) > 1500:
                    print(f"[tool] full output: {len(output)} chars", file=sys.stderr)

            messages.append(
                {
                    "role": "tool",
                    "tool_call_id": tc_id,
                    "name": name,
                    "content": output,
                }
            )

    print(f"\n[stopped after {args.max_steps} tool steps]")


# --------------------------------------------------------------------------- #
# MCP connection + REPL
# --------------------------------------------------------------------------- #

def build_server_params(args) -> StdioServerParameters:
    server_dir = Path(args.server_dir).resolve()
    python = Path(args.python) if args.python else server_dir / "python" / "python.exe"
    script = server_dir / "unity_mcp_server.py"
    lib = server_dir / "Lib"

    if not python.exists():
        raise FileNotFoundError(f"Python not found: {python}")
    if not script.exists():
        raise FileNotFoundError(f"MCP server not found: {script}")

    env = os.environ.copy()
    env["PYTHONPATH"] = str(lib) + (os.pathsep + env["PYTHONPATH"] if env.get("PYTHONPATH") else "")
    env["PYTHONIOENCODING"] = "utf-8"

    extra = ["--mode", "stdio"]
    if args.ws_port:
        extra += ["--ws-port", str(args.ws_port)]
    if args.project_path:
        extra += ["--project-path", str(Path(args.project_path).resolve())]
    if args.verbose:
        extra.append("--verbose")

    return StdioServerParameters(
        command=str(python),
        args=[str(script), *extra],
        env=env,
    )


async def amain(args) -> int:
    server_params = build_server_params(args)

    async with stdio_client(server_params, errlog=sys.stderr) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()

            listed = await session.list_tools()
            mcp_tools = listed.tools
            real_schemas = load_schema_cache(Path(args.server_dir).resolve())
            tools_openai, wrapped = to_openai_tools(mcp_tools, real_schemas, args.verbose)

            print(f"Connected to Unity MCP: {len(mcp_tools)} tools available.", file=sys.stderr)
            if args.list_tools:
                for t in mcp_tools:
                    print(f"- {t.name}: {(t.description or '').splitlines()[0][:100]}")
                return 0

            llm = LlamaClient(
                base_url=args.llama_url,
                model=args.model,
                temperature=args.temperature,
                max_tokens=args.max_tokens,
                no_thinking=args.no_thinking,
            )
            print(f"Model: {llm.resolve_model()}", file=sys.stderr)

            messages: list[dict] = [{"role": "system", "content": args.system}]

            try:
                if args.prompt:
                    messages.append({"role": "user", "content": args.prompt})
                    await run_turn(session, tools_openai, wrapped, messages, llm, args)
                else:
                    print("Interactive mode. Commands: /exit, /tools, /reset\n", file=sys.stderr)
                    while True:
                        try:
                            user = input("you> ").strip()
                        except (EOFError, KeyboardInterrupt):
                            print()
                            break
                        if not user:
                            continue
                        if user in ("/exit", "/quit"):
                            break
                        if user == "/tools":
                            for t in mcp_tools:
                                print(f"- {t.name}: {(t.description or '').splitlines()[0][:100]}")
                            continue
                        if user == "/reset":
                            messages = [{"role": "system", "content": args.system}]
                            print("(history cleared)")
                            continue

                        messages.append({"role": "user", "content": user})
                        await run_turn(session, tools_openai, wrapped, messages, llm, args)
                        print()
            finally:
                llm.close()

    return 0


def main() -> int:
    p = argparse.ArgumentParser(
        description="Connect a local llama.cpp model to the realvirtual Unity MCP server.",
    )
    p.add_argument("--llama-url", default="http://127.0.0.1:9931/v1",
                   help="llama-server base URL (default: http://127.0.0.1:9931/v1)")
    p.add_argument("--model", default=None,
                   help="model name; auto-detected from /v1/models when omitted")
    p.add_argument("-p", "--prompt", default=None,
                   help="run a single prompt and exit (no interactive loop)")
    p.add_argument("--system", default=DEFAULT_SYSTEM_PROMPT, help="system prompt")
    p.add_argument("--max-steps", type=int, default=25,
                   help="max tool-call rounds per user message (default: 25)")
    p.add_argument("--max-tokens", type=int, default=2048,
                   help="max tokens per model answer (default: 2048)")
    p.add_argument("--temperature", type=float, default=0.2)
    p.add_argument("--no-thinking", action="store_true",
                   help="ask the model to skip its reasoning block")
    p.add_argument("--show-reasoning", action="store_true",
                   help="print the model's reasoning content")
    p.add_argument("--save-images", default=None,
                   help="directory for images returned by MCP screenshot tools")
    p.add_argument("--list-tools", action="store_true",
                   help="only list the tools exposed by the Unity MCP server")
    p.add_argument("--server-dir", default=str(DEFAULT_SERVER_DIR),
                   help="path to Assets/StreamingAssets/realvirtual-MCP")
    p.add_argument("--python", default=None,
                   help="python.exe to run the MCP server (default: embedded runtime)")
    p.add_argument("--ws-port", type=int, default=None, help="Unity WebSocket port")
    p.add_argument("--project-path", default=None,
                   help="connect to a specific Unity project instance")
    p.add_argument("-v", "--verbose", action="store_true")
    args = p.parse_args()

    try:
        return asyncio.run(amain(args))
    except KeyboardInterrupt:
        return 130


if __name__ == "__main__":
    sys.exit(main())
