---
id: shell/files
path: The shell
keywords: files, folder, explorer, import, export, recycle bin, owtable, owsheet, picture, open with, before files, on this computer, mount, mounted folder
order: 65
---
# The Files pane

Every world has files and folders of its own. The **Files** tab of the left panel shows them. They are
saved with the world and are not files of your computer, until you export them.

- **New** makes a folder or a file: text, Markdown, a table and more. **Import** copies files or a folder
  from the computer; you can also drag them in from Windows.
- **Double-click** opens a file in a window. Audio files open in one small player; **Play** plays several, or
  those in a folder, also of a folder of this computer. **Open with…** offers other ways to show it. A script file
  is only shown; opening it never runs it.
- Drag files to move them, with Ctrl to copy them. Drag a picture or a table to the desktop in design
  mode to make an Image, or a Document with an editor, that shows it.
- The actions button, or a right-click, has Rename, Duplicate, Delete, Export and Properties.
- **Delete** moves to the **recycle bin**, where you can restore files or remove them for good.
- **Edit in another program** opens a copy; saving it there updates the file here.

## On this computer

Open **On this computer** at the bottom of the pane to look in folders of your own. **Add folder…** asks for
a folder and a name; the list is the same in every world you open here, and is never saved in one.

- You can browse, search by name and open files to look at them. Nothing here can change, rename or delete a
  file of the computer. **Remove from this list…** leaves the folder as it is.
- **Copy into world**, or dragging to the list above, makes files of the world from them.
- Worlds, apps and scripts can't see these folders, or that there are any.
- Links, hidden files and system files aren't shown. ObjectWorld's own folders, and folders that contain
  them, can't be added.

## Mounts: folders a world asks for

A world or an app can ask for a folder of the computer by name, such as "Music". The author lists them in
**World settings → Mounts → Edit…** (or in the settings of an App): a name, what it is for, the file types
that are listed, and whether it is required. That list is saved with the world. The folder isn't.

- **Mounts** then shows in the pane, and in a File browser. **Choose folder…** says who asks and why. Code in
  that world or app will be able to read the files there, and can't change them.
- Your choice stays on this computer. **Actions** has **Choose folder…** and **Forget the folder** to change it.
- An app has only its own mounts, not those of the world it is in. Edit the app to choose its folders, or launch it when they are required.
- A **required** folder is asked for before the world opens, or before the app starts, each time it isn't there.
  Any folder will do, even an empty one. **Cancel** leaves things as they are; at startup it shows your library. You can
  still rename, copy, export and delete such a world there.
- If a folder goes away while the world is open, the world stays open. The folder shows again when it is back.
- A script that launches an app without its required folders gets an error. Click the launcher to be asked.
- A copy of a world you make here uses the same folders. Deleting a world for good forgets them.
- Starting ObjectWorld with `--mount Music=D:\Music` sets a world's folder for that run only.

A **File**, a **Folder** and an **Image** can also have a path of this computer of their own. The inspector then says
**Depends on this computer**, because another one won't have it. **Export world…** lists these objects, and the folders
that whoever gets the world will be asked for.

## Where files show

Documents, spreadsheets and images show these files, so a change in one place shows in the others.
Deleting such an object leaves its file.

An app has files of its own. Edit the app to see them here. What a running app may do with the world's
files is the App's `filesAccess`.

Limits, the space used, **Clean up** and **Check files** are in **Settings → World files**. Worlds from before
there were files are converted when opened, and the original is kept: see [the library](help:shell/library).

For scripts, see [Files from scripts](help:scripting/files) and [Mounts from scripts](help:scripting/mounts). The **World files** sample has one of each type.
