# Spoke-Aedilis

Aedilis puts the administration tools of Windows in one window: services, event logs, scheduled tasks, devices and the registry.

It is made for [Roda](https://github.com/Erlbon/Roda), a desktop for Windows, but it also works alone. *Aedilis* is Latin for the
official who took care of the buildings and streets of Rome.

> [!WARNING]
> Aedilis can change important parts of Windows. A wrong change can stop programs, or stop Windows from starting. Change only what
> you know. Aedilis cannot undo a change for you: see [Before you change something](#before-you-change-something).

## There is no download yet

Aedilis is new and has no release. To try it now, build it yourself: see [Developing](docs/DEVELOPING.md).

You need 64-bit Windows 10 or 11.

> [!WARNING]
> Try Aedilis in a virtual machine first. The scripts that make most of the changes were run in a virtual machine with Windows 11.
> These things were not tried there:
>
> - the buttons on the **Tasks**, **Devices** and **Registry** pages
> - editing and importing a task from the page
> - uninstalling a device, and deleting its driver
> - a user without administrator rights
>
> Aedilis was not tried on Windows 10.

## What it can do

| Page | What you can see | What you can change |
|---|---|---|
| **Services** | Every service, its status and startup type, and which running services need it | Start, stop, restart, and the startup type |
| **Events** | The event logs of this PC, or a saved `.evtx` file | Nothing. You can save events as `.evtx`, `.csv` or `.xml` |
| **Tasks** | The scheduled tasks: when they run, what they do, and how the last run went | Run, end, disable, enable, create, edit, import and delete |
| **Devices** | The devices, their drivers, and the problems that Windows found | Disable, enable, uninstall, and go back to the earlier driver |
| **Registry** | Keys, values, and who has permission to use a key | Create, edit, rename, delete, and import a `.reg` file |

Each page also has a search box, and a button that opens Windows' own tool. Use that tool for what Aedilis cannot do.

The window is in English or Norwegian. With Roda, it uses the language and the look of Roda.

## Before you change something

Windows asks for permission before almost every change. If you answer **No**, nothing changes. Two cases are different:

- A change in `HKEY_CURRENT_USER`, your own part of the registry, needs no permission from Windows.
- If you start Aedilis as administrator, Windows does not ask again. Start it in the normal way.

Aedilis has no undo button. This table shows what you can do after a change:

| Change | How to go back |
|---|---|
| Startup type of a service | Set the earlier type again. Write it down first. |
| Disabled task or device | Press **Enable**. |
| Deleted task | Aedilis saves a copy first, as an `.xml` file in a folder that you choose. Press **Import...** and choose the copy. |
| Edited task | Aedilis saves no copy. Press **Export task...** before you edit. |
| Registry | Aedilis saves what it changes or deletes first, as a `.reg` file in a folder that you choose. Import that file. Aedilis cannot import a large copy itself. It tells you so before the change. Then import the copy in Windows' Registry Editor. |
| Uninstalled device | Press **Scan for changes**. Windows finds a connected device again, but its settings are gone. |

> [!WARNING]
> - **Services:** if you set a service to **Disabled**, nothing can start it. Parts of Windows that need it stop working.
> - **Tasks:** **End** stops the program at once. Unfinished work can be lost.
> - **Devices:** if you disable or uninstall a keyboard, mouse, disk, display or network device, you can lose the use of the PC.
> - **Registry:** make a restore point in Windows before a large change. A `.reg` copy does not remove keys and values that were
>   added, and a key that you rename loses its own permissions.

If a task changed after Aedilis read the list, Aedilis does not edit or delete it. Refresh the list and start again.

Aedilis leaves some registry changes to Windows' Registry Editor: every change in `HKEY_CLASSES_ROOT`, and deleting or renaming a key
that is a link, that holds one, or that Windows can need to start.

An imported task keeps the name of its file, and goes in the top folder. Some copies cannot be imported here, for example a task that
runs as another account. Import these in Windows' Task Scheduler.

## Events that need permission

Windows does not show the **Security** log to everyone. Press **Ask Windows for rights** to see the last 7 days, from a copy of the
log. Aedilis deletes the copy when you open another log, refresh, or close the window.

Files that you save yourself stay where you saved them. Event logs can hold the names of people and PCs. Read them before you share
them.

## Privacy

Aedilis does not use the internet and has no account. It keeps a small settings file with the folders that you
chose and your favourite registry keys. It is in `Home\<your user name>\Aedilis` in the Roda folder (usually `C:\Roda`).
Without Roda on the PC, it is in `%APPDATA%\Spoke-Aedilis`.

## Help and contact

Questions, bugs and ideas: [open an issue](https://github.com/Erlbon/Spoke-Aedilis/issues).

Do not post a security problem in public. Write to [erlbon@proton.me](mailto:erlbon@proton.me).

## For developers

The build, the parts and the rules for administrator rights are in [docs/DEVELOPING.md](docs/DEVELOPING.md).

## Licence

Apache License 2.0, see [LICENSE](LICENSE). For the other code and the font, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
