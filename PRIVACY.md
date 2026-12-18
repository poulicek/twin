# Privacy policy

Twin is a file manager for Windows that runs entirely on your own computer. It has no server of its own and the developer receives no data from it: no accounts, no analytics, no telemetry, no advertising.

## Google Drive (optional)

If you choose to connect Google Drive, Twin asks Google for permission to see and manage your Drive files (the `drive` scope), and uses it only to do what you ask in the program: list folders, open, download, upload, copy, move, rename and delete items.

- Your files and their names are sent directly between your computer and Google. They are never sent anywhere else and are not stored by Twin; a file you open is kept as a temporary copy on your computer and removed later.
- The sign-in token (a refresh token) is stored on your computer only, encrypted for your Windows user, in `%LOCALAPPDATA%\Twin\google.dat`. Your OAuth client ID and secret are stored in `settings.json` in the same folder.
- Twin sends the token only to Google (`www.googleapis.com`, `accounts.google.com`, `oauth2.googleapis.com`).
- *Online accounts → Sign out of Google Drive* deletes the token. You can also revoke Twin's access at <https://myaccount.google.com/permissions>.

Twin's use of information received from Google APIs adheres to the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements.

## Other connections

The same applies to OneDrive (Microsoft Graph, token in `online.dat`). Twin also asks GitHub for new releases of itself (`api.github.com`) and sends nothing about you except what any web request carries, such as your IP address.

## Contact

Questions: open an issue at <https://github.com/poulicek/twin/issues>.
