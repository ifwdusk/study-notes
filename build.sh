#!/bin/sh
API=/usr/lib/mono/4.8-api
mkdir -p out
mcs -target:winexe -optimize+ -langversion:7.2 -codepage:utf8 -nostdlib -noconfig \
  -lib:$API -lib:$API/Facades \
  -r:mscorlib.dll -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
  -r:System.Runtime.Serialization.dll -r:System.Xml.dll \
  -win32icon:app.ico -out:out/StudyNotes.exe src/*.cs
