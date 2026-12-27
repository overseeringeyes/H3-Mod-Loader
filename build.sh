#!/bin/sh
# Makes H3ModLoader.exe with the C# compiler of the .NET SDK. The result runs on any Windows 10 or 11 without installing anything.
# Needs: .NET SDK, the .NET Framework 4.8 reference assemblies, and a shell such as Git Bash.
#   sh build.sh              -> H3ModLoader.exe in this folder
#   OUT="D:/x.exe" sh build.sh   -> somewhere else
cd "$(dirname "$0")" || exit 1
R="C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8"
CSC="$(cygpath -m "$(ls -d "/c/Program Files/dotnet/sdk/"*/Roslyn/bincore/csc.dll | sort -V | tail -1)")"
set --; for x in mscorlib System System.Core System.Xml System.Xaml WindowsBase PresentationCore PresentationFramework System.IO.Compression System.IO.Compression.FileSystem System.Web.Extensions System.Windows.Forms System.Drawing System.Security; do set -- "$@" "-r:$R/$x.dll"; done
dotnet "$CSC" -nologo -noconfig -nostdlib -langversion:latest -optimize+ -deterministic+ -nowarn:1701,1702 "$@" -target:winexe -platform:anycpu "-out:${OUT:-H3ModLoader.exe}" -win32icon:icon.ico -win32manifest:app.manifest -res:ui.xaml,ui.xaml -res:icon.ico,icon.ico \
  Core.cs Library.cs Share.cs Headset.cs Engine.cs Online.cs SelfUpdate.cs App.cs Program.cs
