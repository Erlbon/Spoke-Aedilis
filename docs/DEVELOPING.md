# Spoke-Aedilis for developers

Back to the [README](../README.md).

## Build and test

You need 64-bit Windows 10 or 11 and the .NET 10 SDK.

```powershell
git submodule update --init   # Roda-Look, the box Roda and its Spokes share
dotnet build Aedilis.slnx
dotnet test Aedilis.slnx
.\pack.ps1
```

- The tests change nothing on the PC. The scripts that need rights run without rights in the tests, against names that cannot exist, or
  with the call that changes something taken out.
- To keep the pictures that the tests draw of each page, set `AEDILIS_PICTURES` to a folder first. They show both looks and both
  languages.
- `pack.ps1` stops if something is not committed or if a test fails. It makes `release\Spoke-Aedilis-<version>-win-x64.zip` and
  `SHA256SUMS`, which Roda's Spokes page downloads. The zip includes .NET, with .NET's own licence and notices. A small zip, whose name
  ends in `-net10`, runs on the .NET that Roda's Spokes share. The version is in `Directory.Build.props`.

## The parts

| Folder | What it holds |
|---|---|
| `src/Aedilis` | The program, `aedilis.exe`, and its window |
| `src/Aedilis.Pages` | The five pages, their look, and every visible text (`Texts.cs`) |
| `src/Aedilis.Engine` | What reads Windows, and the scripts that change it |
| `tests/Aedilis.Tests` | The tests |

Each text in `Texts.cs` has English and Norwegian. A test fails if one is missing.

## Start options

`aedilis.exe [services|events|tasks|devices|registry] [--settings <file>]`

- The name opens that page. Without a name, Services opens. Roda's Win+X menu uses `services` and `events`.
- `--settings` names Roda's settings file, from which Aedilis takes the look and the language.
- One window opens for each Windows session and account. A second start sends its page to the first window through a named pipe, and
  ends. If the first window does not answer, the second start opens its own window.
- A program with administrator rights and one without cannot use each other's pipe, so each kind has its own window.

## Administrator rights

The window, the pages and everything that they read run with the user's own rights. For a change, Aedilis starts Windows' own
`powershell.exe` with one fixed script. Windows asks its question (UAC) first, once for each script. The scripts are in
`src/Aedilis.Engine/Rights/RightsScripts.cs`.

Keep these rules when you change a script:

- **Data is never code.** A script is constant text. A name, a query or a file goes in as base64 between single quotes. A task and
  a registry change are also compressed.
- **No double quote and no backslash** in the text, so that Windows' reading of the command line cannot change it.
- **No command from a PowerShell module.** PowerShell looks for these in folders that the user can write to. For the same reason,
  start `sc.exe` and `pnputil.exe` by their full path.
- **Nothing from a file that the user can change** between Windows' question and the run.
- **Never write to a path that the asking program chose.** The script makes its own folder, `Spoke-Aedilis-<id>`, directly under the
  Windows folder. It refuses a folder that already exists. The user can read and delete what is in it, but cannot write there.
- **At most 8000 characters** for the command line. A longer change is refused before Windows asks.

- **Check again before you change something** that the user saw earlier. The script stops if another running service now needs the one
  to stop, or if a task is no longer the one in the list.

The exit code of the script is the Windows error number, or one of Aedilis' own (99996 to 99999). `RightsOutcomes.cs` gives it a
meaning, and the page shows it in words.

A change in `HKEY_CURRENT_USER` needs no rights. The same script then runs as the user, and Windows asks nothing.

## What is stored

| Place | What it holds |
|---|---|
| `<Roda folder>\Home\<user>\Aedilis\settings.json`, or without Roda `%APPDATA%\Spoke-Aedilis\settings.json` | The two folders for copies, and the favourite registry keys |
| `%TEMP%\Spoke-Aedilis` | The copy of a protected log, or of all tasks, while the page needs it |
| `%SystemRoot%\Spoke-Aedilis` | The same, for a program that was started with administrator rights. Only administrators can open it |
| `%SystemRoot%\Spoke-Aedilis-<id>` | The same copy, for the moment before Aedilis moves it to one of the folders above |

The copy of a log is deleted when the user leaves the log, refreshes, or closes the window. The next start deletes what a crash left.

## What is tried, and what is not

A trial on 25 December 2026, in a virtual machine with Windows 11, ran these scripts through Windows' own question:

- **Registry:** changes, saved copies and imports, checked with `reg.exe`.
- **Tasks:** create and replace, as the user and as SYSTEM.
- **Devices:** scan, disable, enable and roll back.

A second trial there on 27 December 2026 used the program's own window, as a user who may answer Yes to Windows' question:

- **Registry:** deleting a key that is a link or holds one is refused, and so is a change in `HKEY_CLASSES_ROOT`. An ordinary key is
  deleted, and Registry Editor puts its copy back with no window of its own (`regedit /s`).
- **Services:** stop and restart with a service that needs the first one, also when another one starts after the list was read.
- **Tasks:** edit and delete, also of a task that changed after the list was read, and "Show all tasks" with and without administrator
  rights from the start.
- **The window:** a second start while the first window is stuck.

These still need a trial before the first release:

- The window of the Devices page.
- Importing a task from the page.
- Uninstalling a device, deleting a real driver package, and a device that Windows refuses to disable.
- A saved `.reg` copy in Registry Editor's own window, and a double-click on one.
- A user without administrator rights who gives an administrator's name and password.
- Windows 10, a physical PC, and a screen reader.

## What is not built

- Services: pause, continue, recovery actions, start parameters, and the account of a service.
- Tasks: more than one trigger or program in the form, and other accounts than the user's own and SYSTEM.
- Registry: changing permissions, values of the types that a copy cannot hold exactly, changes in `HKEY_CLASSES_ROOT`, and deleting or
  renaming a link or a key directly below `HKEY_LOCAL_MACHINE\SYSTEM`.

A button on each page opens Windows' own tool for these.
