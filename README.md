# WingMan public preview

This Windows app displays “WingMan will be released when ready.”

The app checks the public preview channel using HTTPS. It sends its preview version and can open the download page when you choose to. It uses Windows system libraries. The project includes no simulator SDK, add-on files, aircraft code, or third-party assets.

To build it, run `build.cmd` from an x64 Native Tools Command Prompt for Visual Studio with the Windows SDK installed. The executable will be in `build\WingMan.exe`.

An update from a supported older installer asks before keeping the preview. Choosing No lets the existing updater restore the previous executable.
