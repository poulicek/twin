# Twin

A dual-pane file manager: each panel shows one place and works on the items in it.

## Language

**Place**:
What a panel can show: This PC, a folder, a ZIP archive or a OneDrive folder.
_Avoid_: location, directory, source

**Saved place**:
A place the user keeps for quick access: the home folder, a hot path (a number key) or a favorite. It stays saved when it cannot be reached.
_Avoid_: bookmark, preset

**Search**:
A text to look for with its options, in a place and what lies below it. Its results fill the panel but are not a place of their own.
_Avoid_: find, query, filter (a filter only hides items of the open folder)

**Hit**:
An item a search found. It stays where it is; renaming, moving or deleting it acts on the item in its own folder.
_Avoid_: match, result row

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
