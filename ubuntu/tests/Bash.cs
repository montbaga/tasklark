namespace Tasklark.Tests;

/// <summary>The stand-ins for the apps of the AIs, which the shared tests write for PowerShell, as Bash has them.</summary>
internal static class Bash
{
    private const string Tells = """
        : > "$(dirname "$0")/$$.pid"
        job=$(cat)
        echo '{"type":"assistant","message":{"content":[{"type":"text","text":"at work"}]}}'
        echo '{"type":"result","subtype":"success","is_error":false,"result":"'$$'"}'

        """;

    /// <summary>A small program at `path`.</summary>
    public static void Program(string path, string script)
    {
        File.WriteAllText(path, "#!/bin/bash\n" + script + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public static string For(string script)
    {
        if (script.Contains("$isFirst", StringComparison.Ordinal)) return """
            first=$(ls "$(dirname "$0")" | grep -c '\.pid$')
            : > "$(dirname "$0")/$$.pid"
            if [ "$first" = 0 ]; then sleep 60; fi
            echo '{"type":"system","subtype":"init"}'
            sleep 7
            echo '{"type":"result","subtype":"success","is_error":false,"result":"'$$'"}'

            """;
        if (script.Contains("$ok = ", StringComparison.Ordinal)) return """
            job=$(cat); all="$*"; ok=False
            [[ $job == *'find a hotel'* && $all == *'--tools WebSearch --strict-mcp-config'* && $all == *'--permission-mode dontAsk'* && -z $CLAUDECODE && -z $(ls) ]] && ok=True
            echo '{"type":"assistant","message":{"content":[{"type":"text","text":"'$$'"}]}}'
            echo '{"type":"result","subtype":"success","is_error":false,"result":"'$ok'"}'

            """;
        if (script.Contains("Start-Process ping", StringComparison.Ordinal)) return """
            sleep 60 > /dev/null 2>&1 &
            echo '{"type":"assistant","message":{"content":[{"type":"text","text":"'$!'"}]}}'
            sleep 60

            """;
        if (script.Contains("[char]27", StringComparison.Ordinal)) return "job=$(cat)\nprintf '\\033[35m> \\033[0mLooking.\\n\\n\\033[1mTwo hats.\\033[0m\\n'\n";
        if (script.Contains("Test-Path", StringComparison.Ordinal))
        {
            var mark = script.Split('\'')[1];
            var speaks = script.Contains("'True' -eq 'True'", StringComparison.Ordinal);
            return $"if [ ! -e '{mark}' ]; then\n  : > '{mark}'\n  job=$(cat)\n" + (speaks ? "  echo '{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"at work\"}] } }'\n" : "") + "  exit 3\nfi\n" + Tells;
        }
        return script switch
        {
            "Start-Sleep 60" => "sleep 60\n",
            "exit 3" => "exit 3\n",
            _ when script.Contains("$job = [Console]::In.ReadToEnd()", StringComparison.Ordinal) => Tells,
            _ => throw new NotSupportedException("A stand-in that Bash.cs does not know yet:\n" + script),
        };
    }
}
