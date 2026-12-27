#!/usr/bin/env python3
"""Makes the Windows installer from a folder with the game: windows_setup.py <game-folder> <setup.exe>
It installs for the one user, without an administrator's rights. The uninstaller deletes the files that were installed, by their
names, and leaves what the player has put beside them; the saved games are elsewhere and stay. makensis is MAKENSIS (with
NSISDIR), else ~/deps/nsis, else the one on the PATH."""
import os
import pathlib
import subprocess
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
game, setup = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve()
version = (REPO / "VERSION.txt").read_text().strip()
numbers = ".".join((version.split("-")[0].split(".") + ["0"] * 4)[:4])


def windows(path):
    return str(path).replace("/", "\\").replace("$", "$$")


files = sorted(p.relative_to(game) for p in game.rglob("*") if p.is_file())
folders = sorted({parent for f in files for parent in f.parents if str(parent) != "."}, key=lambda d: (-len(d.parts), str(d)))
install, remove, here = [], [], None
for f in files:
    if f.parent != here:
        here = f.parent
        install.append('  SetOutPath "$INSTDIR"' if str(here) == "." else f'  SetOutPath "$INSTDIR\\{windows(here)}"')
    install.append('  File "' + str(game / f).replace("$", "$$") + '"')
    remove.append(f'  Delete "$INSTDIR\\{windows(f)}"')
remove += [f'  RMDir "$INSTDIR\\{windows(d)}"' for d in folders]
size = sum((game / f).stat().st_size for f in files) // 1024
languages = "\n".join(f'!insertmacro MUI_LANGUAGE "{name}"' for name in ("English", "French", "German", "Czech"))

SCRIPT = r'''Unicode true
!include "MUI2.nsh"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\GalaxyEggbertNet"
Name "Galaxy Eggbert"
OutFile "@SETUP@"
InstallDir "$LOCALAPPDATA\Programs\Galaxy Eggbert"
InstallDirRegKey HKCU "${KEY}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
BrandingText "Galaxy Eggbert @VERSION@"
VIProductVersion "@NUMBERS@"
VIAddVersionKey "ProductName" "Galaxy Eggbert"
VIAddVersionKey "FileDescription" "Galaxy Eggbert @VERSION@"
VIAddVersionKey "FileVersion" "@VERSION@"
VIAddVersionKey "ProductVersion" "@VERSION@"
VIAddVersionKey "LegalCopyright" "GNU GPL version 3"
!define MUI_ICON "@REPO@/packaging/icon.ico"
!define MUI_UNICON "@REPO@/packaging/icon.ico"
!define MUI_FINISHPAGE_RUN "$INSTDIR\GalaxyEggbert.exe"
!insertmacro MUI_PAGE_LICENSE "@REPO@/LICENSE"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
@LANGUAGES@

Section "Galaxy Eggbert"
  SectionIn RO
  ; An older version may have files that this one has not.
  IfFileExists "$INSTDIR\Uninstall.exe" 0 +2
    ExecWait '"$INSTDIR\Uninstall.exe" /S _?=$INSTDIR'
@INSTALL@
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Galaxy Eggbert.lnk" "$INSTDIR\GalaxyEggbert.exe"
  WriteRegStr HKCU "${KEY}" "DisplayName" "Galaxy Eggbert"
  WriteRegStr HKCU "${KEY}" "DisplayVersion" "@VERSION@"
  WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\GalaxyEggbert.exe"
  WriteRegStr HKCU "${KEY}" "Publisher" "openeggbert"
  WriteRegStr HKCU "${KEY}" "URLInfoAbout" "https://galaxyeggbert.com"
  WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${KEY}" "EstimatedSize" @SIZE@
  WriteRegDWORD HKCU "${KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${KEY}" "NoRepair" 1
SectionEnd

Section /o "Desktop shortcut"
  CreateShortcut "$DESKTOP\Galaxy Eggbert.lnk" "$INSTDIR\GalaxyEggbert.exe"
SectionEnd

Section "Uninstall"
@REMOVE@
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\Galaxy Eggbert.lnk"
  Delete "$DESKTOP\Galaxy Eggbert.lnk"
  DeleteRegKey HKCU "${KEY}"
SectionEnd
'''
script = SCRIPT
for name, value in {"SETUP": setup, "VERSION": version, "NUMBERS": numbers, "REPO": REPO, "LANGUAGES": languages, "SIZE": size,
                    "INSTALL": "\n".join(install), "REMOVE": "\n".join(remove)}.items():
    script = script.replace(f"@{name}@", str(value))

own = pathlib.Path.home() / "deps/nsis/usr"
environment = dict(os.environ)
makensis = environment.get("MAKENSIS") or (str(own / "bin/makensis") if (own / "bin/makensis").exists() else "makensis")
if makensis == str(own / "bin/makensis"): environment.setdefault("NSISDIR", str(own / "share/nsis"))
subprocess.run([makensis, "-V2", "-INPUTCHARSET", "UTF8", "-"], input=script.encode(), env=environment, check=True)
