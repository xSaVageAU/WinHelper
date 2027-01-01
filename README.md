# WinHelper

A small Windows app for someone who isn't technical. They say what's wrong in plain words, the app looks at the PC, and it
explains the problem simply. It can offer a fix, or make a report for the person who usually helps them.

## Giving it to someone

1. Make an [OpenRouter](https://openrouter.ai) key with a small **spending limit**, such as $1.
2. Download `WinHelper` from the latest successful run on the repository's **Actions** tab, and unzip it.
3. Copy `winhelper.example.json` to `winhelper.json` and fill in the key, your name and any notes about their PC.
4. Send them the folder. They need to **unzip it first**, then open `WinHelper.exe`.

Windows will probably warn that the publisher is unknown, because the app isn't signed: **More info**, then **Run anyway**.
It then asks for permission to make changes, which it needs to read update logs and run fixes.

The key sits in `winhelper.json` as plain text, so anyone with the folder can use it. The spending limit is the protection.
That file is ignored by git. Keep it that way.

## What it can and can't do

- **Checks** only read. They cover updates, drives, crashes, drivers, programs, speed, internet and sound.
- **Fixes** come from a fixed list in [`Toolbox.cs`](src/WinHelper.App/Pc/Toolbox.cs). The AI can suggest one by name; it can't
  write or run commands. Nothing runs until the person agrees to it.
- **Reports** work without the AI, so they still work when the internet doesn't.
- User names, PC names, emails and account IDs are removed where the app can spot them before anything is sent to the AI or saved in
  a report. The rest of the check results do go to the AI provider.
- It keeps a short diary of what it said and which fixes ran in `C:\ProgramData\WinHelper\history.txt`, so it doesn't repeat itself.
- It can't help if Windows doesn't start.

## Working on it

`WinHelper.Core` holds the conversation, log reading, privacy and report code, and runs anywhere. `WinHelper.App` holds the screens,
checks and fixes, and needs Windows to run, though it compiles on Linux and macOS.

```bash
dotnet test tests/WinHelper.Core.Tests
```

```bash
dotnet publish src/WinHelper.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out/WinHelper
```

Tests that change Windows settings are skipped everywhere except GitHub's build machine.

To add a check or fix, write a class next to the existing ones and list it in `Toolbox.cs`.
