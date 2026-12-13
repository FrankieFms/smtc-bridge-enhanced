# -*- mode: python ; coding: utf-8 -*-
import os
from PyInstaller.utils.hooks import collect_all

# The icon is shared with the C# version, one folder up
ICON = os.path.join(SPECPATH, '..', 'smtc-bridge.ico')

# Initialize lists
datas = [(ICON, '.')]
binaries = []
hiddenimports = ['winsdk', 'winsdk._winrt']

# Collect all necessary files for complex packages
for pkg in ['winsdk', 'plyer']:
    tmp_ret = collect_all(pkg)
    datas += tmp_ret[0]
    binaries += tmp_ret[1]
    hiddenimports += tmp_ret[2]

# Add specific platform backend for plyer to ensure notification support
hiddenimports.append('plyer.platforms.win.notification')

a = Analysis(
    ['smtc-bridge.pyw'],
    pathex=[],
    binaries=binaries,
    datas=datas,
    hiddenimports=hiddenimports,
    hookspath=[],
    hooksconfig={},
    runtime_hooks=[],
    excludes=[],
    noarchive=False,
    optimize=0,
)
pyz = PYZ(a.pure)

exe = EXE(
    pyz,
    a.scripts,
    a.binaries,
    a.datas,
    [],
    name='SMTC-Bridge',
    debug=False,
    bootloader_ignore_signals=False,
    strip=False,
    upx=True,
    upx_exclude=[],
    runtime_tmpdir=None,
    console=False,
    disable_windowed_traceback=False,
    argv_emulation=False,
    target_arch=None,
    codesign_identity=None,
    entitlements_file=None,
    icon=[ICON],
)