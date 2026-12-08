# DevFlow: UI automation for the macOS build

Debug builds of the macOS head can host [DevFlow](https://www.nuget.org/packages/LeXtudio.DevFlow.Agent.Uno), a
small HTTP server inside the app. It lets a script, a test or a coding agent look at the running UI and drive it
by element id.

## What it is for

- **Reading the UI.** `tree` returns the live visual tree as JSON: element ids, types, text, bounds. A check can
  assert "the sidebar has an item named Downloads" instead of comparing screenshots.
- **Driving the UI.** `tap`, `fill`, `key` and `scroll` act on an element by id, so a script does not depend on
  where the window is on screen.
- **Screenshots of the app only.** `screenshot` returns the window's own pixels, not the desktop.
- **Named actions.** Methods marked `[DevFlowAction]` are listed by `actions` and called with `invoke`. None are
  defined yet; they are the place for test hooks such as "open this folder".

`scripts/linux/headless-run.sh` gives Linux a private display to run UI checks on. macOS has no equivalent, and this
is the closest thing, although the app still opens a window on the desktop.

## When it runs

- The package is referenced only by **Debug** builds of the macOS head (`FILES_DEVFLOW` in `Files.App.csproj`).
  Release builds and `scripts/macos/publish.sh` do not contain it. Linux builds are not affected.
- Even in a Debug build the agent starts only when `FILES_DEVFLOW_AGENT=1` is set.
- It listens on `localhost:9345` (`DEVFLOW_AGENT_PORT` changes the port). Requests that change the UI need a
  lease, which `devflow.sh` claims for you.

## Using it

```sh
DEVFLOW_HOME="$(mktemp -d)" scripts/macos/devflow.sh run   # build, launch, wait for the agent
scripts/macos/devflow.sh status
scripts/macos/devflow.sh tree /tmp/tree.json
scripts/macos/devflow.sh tap <elementId>
scripts/macos/devflow.sh screenshot /tmp/window.png
scripts/macos/devflow.sh stop
```

`DEVFLOW_HOME` gives the app a throwaway home directory, so it does not read or change your settings. The script
needs `curl` and `jq`.
