namespace Alpaxis.Forge.Protocol.Testing;

/// <summary>Puts a small extension on the disk: it greets, writes down what it is sent, ends by itself when a script says <c>die</c> and leaves a file when it is asked to end.</summary>
public static class FakeExtension
{
    private const string Windows = """
        $folder = $PSScriptRoot
        $lines = New-Object IO.StreamReader([Console]::OpenStandardInput(), (New-Object Text.UTF8Encoding $false))
        while ($null -ne ($line = $lines.ReadLine())) {
            if ($line -match '"type":"start"') { '{"display":"hello"}'; [Console]::Error.WriteLine('a warning') }
            elseif ($line -match '"type":"stop"') { Set-Content "$folder/stopped" 'x'; exit 0 }
            elseif ($line -match 'die') { exit 3 }
            else { [IO.File]::AppendAllText("$folder/seen", $line + "`n"); '{"display":"pressed"}' }
        }
        """;
    private const string Unix = """
        #!/bin/sh
        while IFS= read -r line; do
            case "$line" in
                *'"type":"start"'*) echo '{"display":"hello"}'; echo 'a warning' >&2;;
                *'"type":"stop"'*) echo x > stopped; exit 0;;
                *die*) exit 3;;
                *) printf '%s\n' "$line" >> seen; echo '{"display":"pressed"}';;
            esac
        done
        """;

    /// <summary>Writes the extension <c>helper</c>, called Script Helper, with a button above and one below the script.</summary>
    /// <param name="root">The folder with the extensions.</param>
    /// <returns>Its own folder.</returns>
    public static string Write(string root)
    {
        string folder = Path.Combine(root, "helper");
        Directory.CreateDirectory(folder);
        string entry = OperatingSystem.IsWindows() ? "talk.cmd" : "talk.sh";
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(folder, "talk.ps1"), Windows);
            File.WriteAllText(Path.Combine(folder, entry), "@powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0talk.ps1\"\r\n");
        }
        else
        {
            File.WriteAllText(Path.Combine(folder, entry), Unix.ReplaceLineEndings("\n") + "\n");
            File.SetUnixFileMode(Path.Combine(folder, entry), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        File.WriteAllText(Path.Combine(folder, "extension.json"), $$"""
            { "id": "helper", "name": "Script Helper", "version": "1.2.0", "publisher": "Tester", "entry": "{{entry}}", "capabilities": ["script-read"], "ui": ["output-tab"],
              "windowActions": [ { "kind": "script-editor", "id": "format", "label": "Format" }, { "id": "lint", "label": "Lint Code", "placement": "bottom", "icon": "gtk:dialog-information" } ] }
            """);
        return folder;
    }
}
