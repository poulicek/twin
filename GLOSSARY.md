# Twin

A dual-pane file manager: each panel shows one place and works on the items in it.

## Language

**Place**:
What a panel can show: This PC, the favorites, a folder, an archive (ZIP; 7z and RAR read-only), a folder of an online service or of a device.
_Avoid_: location, directory, source

**Online service**:
An account-backed drive reached over the network without syncing: OneDrive (`onedrive:\`) or Google Drive (`gdrive:\`). It owns its paths, sign-in, names and what delete means (recycle bin or trash). Twin sees one only through `IOnlineService`; each service is an adapter, and `OnlineServices` finds the service and the account of a path.
_Avoid_: cloud, provider, backend; asking "is it Google?" outside an adapter

**Device**:
A camera, phone or player connected without a drive letter, whose files Windows reaches by asking it. A place that is only read. (A card or stick with a letter is a drive.)
_Avoid_: portable device, MTP drive

**Saved place**:
A place the user keeps for quick access: the home folder, a hot path (a number key) or a favorite. It stays saved when it cannot be reached; a favorite whose folder or file was deleted does not.
_Avoid_: bookmark, preset

**Search**:
A text to look for with its options, in a place and what lies below it. Its results fill the panel but are not a place of their own.
_Avoid_: find, query, filter (a filter only hides items of the open folder)

**Filter**:
Which files of a folder and its subfolders a transfer is about, written like the text of a search. (The filter of a panel, Ctrl+F12, only hides items.)

**Import**:
A copy of the photos and videos of a card or device to a folder that is remembered, offered when it is connected.
_Avoid_: sync

**Skip existing**:
A transfer that asks nothing: a file that is there already with the same content is skipped, one that only shares the name arrives under a number.
_Avoid_: sync, merge

**Hit**:
An item a search found. It stays where it is; renaming, moving or deleting it acts on the item in its own folder.
_Avoid_: match, result row

**Duplicates**:
Files with the same contents, whatever their names; those that are the same form a **group**. The oldest of a group is the one that stays, the others are the **extra copies**.
_Avoid_: twins, originals

**Transfer**:
Copying or moving items from one place to another.
_Avoid_: sync, upload / download (those are only ways a transfer happens)

**Online-only file**:
A file in a synced OneDrive folder whose contents are not on this device; reading it would download it.
_Avoid_: placeholder, cloud file, OneDrive (that is the drive opened without syncing)

**Repository folder**:
The top folder of a Git repository, seen as an item: in the list above it, or as ".." inside it. Commands on it concern the whole repository.
_Avoid_: repo root, project folder

**Editing session**:
One use of the panel's inline editor, from the key that opens it (F2, F7, the address key) until Enter or Esc. It decides what is suggested and what Enter comes to; the panel only shows it.
_Avoid_: editor (that is the text box), edit mode

**Thumbnail**:
The small picture of one file, as it is shown (turned upright), from Windows or from the online service. With it comes its **shape** (width to height), which is known before the picture is. The preview card and the tiles view both get them from `Thumbnails`.
_Avoid_: preview (that is the card beside the cursor row), image

**Tiles view**:
A panel shown as a gallery of the pictures and videos of its folder or of the search results, switched by the grid button right of the address bar (it is there only while there is something to show). The folders and other files are left out while it is on (duplicates are shown whatever their kind), and any other place shows the list again (not beside a plain list: there they go along). Sorted by **Taken** they stand under the name of each month, as the media of a plain list do.
_Avoid_: gallery mode, thumbnail view (a thumbnail is the picture of one file)

**Plain list**:
The narrow list beside an enlarged view: each item with its icon and its name without the ending, no columns. It is the same one whatever is viewed. Its **filter** shows all files, or only the texts or the media (pictures and videos), these two by the month they were created (media: taken; when the file does not say it, the older of its dates of creation and last change).
_Avoid_: simplified list, compact list, mode

**Browsing**:
Going through a plain list with the other panel showing what its cursor is on: the preview of a file, the tiles of the folder itself for ".." (under the filter Media), nothing for a folder. Not a mode: it is there while a view is open.
_Avoid_: notes, media mode, gallery mode

**View** (F3 view):
The item under one panel's cursor shown large, over the other panel (with one panel over its own). **Active** = the view has the keys' attention, not the list.
_Avoid_: preview pane, viewer window (the **preview card** is the small one beside the cursor row)

**Twinpad** (the pad):
The text editor in a window of its own. A text is **popped out** of the view into it, and **popped in** to be shown by the view again.
_Avoid_: editor window, notepad

**Sticky note** (the note):
Twinpad made small, with a yellow band along its upper edge, only read but for completing tasks. Being on top of other windows is not part of it, but switches it on and off.
_Avoid_: pinned mode, compact view

**Task**:
A bulleted item of a text with a square (**open**) or a check mark (**done**) emoji in place of its bullet, shown with a check box. **Completing** it exchanges the one for the other.
_Avoid_: to-do, checkbox item; `[ ]` / `[x]` stay as written and are none
