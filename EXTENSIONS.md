An extension is a program that adds buttons to the script editor of the studio. It gets the script a button was pressed in and writes lines that are shown in the output. It runs with the rights of the user, in its own folder.

## Where they are

Each extension has a folder of its own in `extensions` in the user folder of Remote Control (`%APPDATA%\Alpaxis\RC\extensions` on Windows, `~/.alpaxis/RC/extensions` elsewhere) or beside the program. Settings > Script > Extensions turns them on; "Manage Extensions..." lists them, and "Open Folder" there opens the first of the two folders. A new extension is off until its box is ticked. Both programs share the folder and which extensions are on.

## `extension.json`

```json
{
  "id": "script-helper",
  "name": "Script Helper",
  "version": "1.0.0",
  "publisher": "Your name",
  "runtime": "python",
  "entry": "main.py",
  "ui": ["output-tab"],
  "windowActions": [
    { "id": "count", "label": "Count Lines", "placement": "top", "icon": "file:count.png" }
  ]
}
```

| Field | Meaning |
|---|---|
| `id`, `name`, `version` | Needed. The id has no spaces, and no other extension has it |
| `entry` | The file that is run, inside the folder. Needed unless `mode` is `auto` |
| `runtime` | The program that runs the entry, such as `python` or `node`; leave it out when the entry is a program itself |
| `ui` | `output-tab` gives its output a tab from the start |
| `windowActions` | The buttons: `placement` is `top` or `bottom`, `icon` a PNG in the folder or in its folder `images` |
| `capabilities` | What it needs, shown under Details |

The same fields can stand as `name = value` lines in `extension.ini`; a button is then `script-editor:id:label`, and several are separated by commas. An extension with the runtime `dotnet-plugin` is a library for Remote Control. It is listed here but does not run.

## Messages

Each message is one line of JSON in UTF-8. The studio writes to the standard input of the extension:

- `{"type":"start","protocol":"json-lines"}` after it was started.
- A pressed button:

```json
{"id":"window-action-1","method":"window/action","params":{"action":"count","context":{"windowId":"weapons:-Shop","kind":"script-editor","title":"-Shop","scriptType":"weapons","scriptName":"-Shop","text":"function onCreated() {\n}\n","selection":""}}}
```

- `{"type":"stop"}` when it has to end. It is ended by force after 0.75 seconds.

`scriptType` is `weapons`, `classes`, `npcs` or `text` for a file. `text` is what the editor holds, saved or not.

What the extension writes to its standard output or error is shown line by line. Of a JSON object the text of `display`, `text` or `message` is shown, and nothing of one with the type `ready`, `status` or `response` that has none of them. Write the lines at once, without a buffer.

## Example

```python
import json
import sys

sys.stdin.reconfigure(encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
for line in sys.stdin:
    message = json.loads(line)
    if message.get("type") == "stop":
        break
    if message.get("method") == "window/action":
        script = message["params"]["context"]
        print(json.dumps({"display": f"{script['scriptName']}: {len(script['text'].splitlines())} lines"}))
```
