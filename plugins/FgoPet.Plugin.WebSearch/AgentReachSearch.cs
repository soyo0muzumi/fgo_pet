namespace FgoPet.Plugin.WebSearch;

/// <summary>Uses the existing per-user uv installation without running its setup, CLI or other channels.</summary>
internal static class AgentReachSearch
{
    public static string? PythonPath()
    {
        var tools = Environment.GetEnvironmentVariable("UV_TOOL_DIR");
        if (string.IsNullOrEmpty(tools))
        {
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(roaming)) return null;
            tools = Path.Combine(roaming, "uv", "tools");
        }
        if (!Path.IsPathFullyQualified(tools)) return null;
        return Path.Combine(tools, "agent-reach", "Scripts", "python.exe");
    }

    public static string? RuntimeError() => File.Exists(PythonPath()) ? null : "WEB_SEARCH_AGENT_REACH_MISSING";

    // Query data comes only through stdin. The pinned library's Exa routine does not
    // load credentials or browser state. Refuse redirects so the approved recipient
    // cannot be changed by an upstream response.
    public const string Adapter = """
        import json, sys, urllib.error, urllib.request
        from importlib.metadata import version

        class NoRedirect(urllib.request.HTTPRedirectHandler):
            def redirect_request(self, *args, **kwargs):
                return None

        def send(**fields):
            print(json.dumps(dict(protocolVersion=1, **fields)))

        def main():
            try:
                if version("agent-reach") != "1.6.1":
                    raise ImportError()
                from agent_reach.channels.web import WebChannel
                from agent_reach.runtime.result import ReachError
            except Exception:
                send(success=False, errorCode="WEB_SEARCH_AGENT_REACH_UNSUPPORTED")
                return
            urllib.request.install_opener(urllib.request.build_opener(NoRedirect()))
            request = json.loads(sys.stdin.buffer.read(16385))
            limit = request["maxResults"]
            try:
                items = WebChannel()._exa_search(query=request["query"], limit=limit, timeout=30)
            except ReachError as error:
                code = {"RATE_LIMITED": "WEB_SEARCH_RATE_LIMITED", "NOT_FOUND": None}.get(
                    error.code, "WEB_SEARCH_NETWORK_FAILED")
                if code is None:
                    send(success=True, results=[])
                else:
                    send(success=False, errorCode=code)
                return
            except (TimeoutError, urllib.error.URLError) as error:
                reason = getattr(error, "reason", None)
                if isinstance(error, urllib.error.HTTPError) and error.code == 429:
                    code = "WEB_SEARCH_RATE_LIMITED"
                elif isinstance(error, TimeoutError) or isinstance(reason, TimeoutError):
                    code = "WEB_SEARCH_TIMEOUT"
                else:
                    code = "WEB_SEARCH_NETWORK_FAILED"
                send(success=False, errorCode=code)
                return
            except (ValueError, KeyError, TypeError):
                send(success=False, errorCode="WEB_SEARCH_RESPONSE_INVALID")
                return
            results = []
            truncated = len(items) > limit
            for item in items[:limit]:
                title, url, snippet = (item.get(k) for k in ("title", "url", "text"))
                if not title or not url or len(url) > 2048:
                    truncated = True
                    continue
                snippet = snippet or ""
                results.append(dict(title=title[:256], url=url, content=snippet[:2000],
                                    titleTruncated=len(title) > 256, snippetTruncated=len(snippet) > 2000))
            send(success=True, results=results, truncated=truncated)

        main()
        """;
}
