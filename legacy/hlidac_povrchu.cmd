@echo off
rem Hlidac povrchu (app\legacy\povrch.py watch): F7 ve hre -> C:\addonlab\app\data\povrchy\<material>\prompt.txt,
rem obrazek do C:\addonlab\surfaces -> zpracovani a nasazeni po zavreni hry. Konec = zavrit okno nebo Ctrl+C.
title Hlidac povrchu (F7)
cd /d C:\addonlab
"C:\Program Files\LibreOffice\program\python.exe" -u app\legacy\povrch.py watch
pause
