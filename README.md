# Spoke-Aedilis

The administration tools of Windows, in one window with a strip of pages: **Services**, **Events**, **Tasks**, **Devices** and
**Registry** are built. A Spoke of
[Roda](https://github.com/Erlbon/Roda). *Aedilis* is Latin for the aedile, the Roman official who kept the city's
buildings, streets and markets in order. Like every Roda Spoke, it has a repository and a licence of its own: Apache 2.0.

It is a program of its own: it runs with or without Roda. Roda's setup is to carry a starting copy, and the Spokes page
to update it from this repository's releases (`Spoke-Aedilis-<version>-win-x64.zip`, made by `pack.ps1`); Roda's
Win+X menu lines for Services and Event Viewer are to start it on its Services and Events pages, and a second click
comes to the same window. That side is a pull request in Roda's repository. The decisions behind it are in Roda's
`docs/ROADMAP.md`: card 4274A and the cards 4282-4288.

**Status, 25 Dec 2026: built, not released.** The pages, the scripts and their failure paths are tested. The program has
been run in a Windows 11 virtual machine, as an administrator, through Windows' real question: start, restart,
startup type, answering No, the Security log, a second start, Roda's settings. Not tried: a standard user who gives an
administrator's name and password, a physical PC, Windows 10, a screen reader. The Tasks buttons (run, end, disable,
enable, delete, show all) are tested here against tasks that cannot exist and with made-up answers from Windows, and their
scripts were run in the virtual machine through Windows' real question against tasks made there (the pages themselves
were not driven in the machine).

## What it does

- **Services.** Every service with its status and startup type, searched by name, filtered by All, Running or
  Stopped, with the account, the program, what it needs and which running services need it. **Start, Stop,
  Restart** and the **startup type** (Automatic, Automatic (delayed start), Manual, Disabled) are buttons with a
  shield. Stopping or restarting a service that running services need first names them and waits for your answer; the
  change stops exactly those, each before what it needs. A refusal from Windows is said in plain words with its error
  number; for a disabled service the way out is a button, "Set to Manual and start". Not built: pause and resume,
  recovery actions, start parameters. A button opens Windows' own Services for those.
- **Events.** The logs of this PC, or a saved `.evtx` file, newest first, a page at a time, narrowed by level, time
  and words; copy an event; save what matches as `.evtx`, `.csv` or `.xml`; open a saved `.evtx`. It never clears or
  changes a log. The **Security** log is kept from a plain user by Windows: after one Windows question, the page shows
  the last 7 days from a copy of the log, which is deleted when you leave the log, close the window or refresh (which
  asks again). A button opens Windows' own Event Viewer.
- **Tasks.** The scheduled tasks with when each runs and what it does, in words, and how its last run went; searched,
  filtered by All, Running, Disabled or Failed last time, with or without Windows' own, sorted by any column; copy a
  task, save the list as `.csv`, export a task as `.xml`. For the picked task, buttons with a shield: **Run now** and
  **End** (each first asks and shows the program), **Disable** (asks one more sentence for a task in Microsoft's own
  folder) and **Enable**, and **Delete**, which first saves the task as an `.xml` file in a folder you choose once, and
  deletes only if that worked. Windows leaves out the tasks that only an administrator may see: **Show all tasks**
  asks Windows once and lists every task from a copy (Refresh asks again). Not built yet: making and editing a task,
  importing one. A button opens Windows' own Task Scheduler for those.
- **Devices.** The devices Windows knows, by class, with their driver (version, date, provider), whether they work and,
  for one that does not, Windows' problem number in words; searched (name, class, maker, hardware id), filtered by All,
  With a problem or Disabled, with or without the devices that are not connected now (hidden by default, as in Device
  Manager); copy a device, save the list as `.csv`. It changes nothing yet: a button opens Windows' own Device Manager
  for that.
- **Registry.** The five hives as a tree that reads a key only when it is opened, with the picked key's values (name,
  type, data; numbers in hexadecimal and decimal, binary as hexadecimal bytes) and the picked value's whole data below;
  go to a path (as Registry Editor writes it, or with HKLM, HKCU and the other short names); find key names, value names
  and data from the picked key, or from every hive that holds its own data, in the background, with Stop, at most 1000
  matches; a click on a match goes to it; copy path, name and value. It only reads. A key that Windows keeps closed to a
  plain user is shown and says so when it is picked. The search leaves out binary data and `CurrentControlSet` (a link to
  one of the ControlSets, which it visits anyway). A button opens Windows' own Registry Editor.
- **The window.** One window for each Windows session and each kind of rights (a program started with administrator
  rights has its own). Roda's look (Metal Light or Dark, from Roda's settings) and words (English and Norwegian, from
  Roda's language). Every button, box and list has a name for a screen reader, tested
in both languages; not tried with a real screen reader.

## How administrator rights are asked for

Nothing of this program runs with administrator rights. The window, the pages and everything they read run as you.
Each change is one fixed line of Windows PowerShell that Windows' own `powershell.exe` runs after Windows' own
question (UAC), once for each change; the exit code that comes back is the Windows error number, which the page turns
into words. The line is a constant: what varies (a service's name, a log's name, a query, a file) is passed as base64
between single quotes, so it is data and never code, whatever characters it holds. The text holds no double quote and
no backslash, so Windows' reading of a command line cannot change it either. It asks PowerShell for no command out of a
module and starts `sc.exe` by its full path, because PowerShell looks through the PATH and the user's own module
folders for a command it has not loaded yet, and a user can write there. The scripts are in
`src/Aedilis.Engine/Rights/RightsScripts.cs`, with tests that run them without rights against names that cannot exist.

What is left on disk: the copy of the Security log that the Events page reads, in this program's own folder in the
temporary folder (a program started with administrator rights has a folder of its own, so that neither deletes the other's
copy; deleted when you leave the log, close the window or refresh; a copy that a crash, or closing the window
while Windows is still making it, left behind is deleted the next time the program starts); the same folder holds the
copy of all tasks for as long as it takes to read it; the `.xml` copies of tasks you delete, in the folder you chose;
and one small settings file in your profile (`Spoke-Aedilis\settings.json` under your application data) that
remembers that folder.

## Build and test

```powershell
dotnet build Aedilis.slnx
dotnet test  Aedilis.slnx
```

Windows 10 or 11, 64-bit, .NET 10. Set `AEDILIS_PICTURES` to a folder before the tests to keep the pictures they draw
of each page (both looks, both languages), made in memory without a window.
