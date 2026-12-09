"""Prepare an isolated offline debugger profile; never launch or attach a process.

The installed C# schemas expose Hot Reload as machine-scoped VS Code settings,
not per-attach fields. Keep those settings in this separate user-data directory.
Copy debugger extension bundles rather than sharing the user's writable directory.
"""
import argparse
import hashlib
import json
from pathlib import Path
import shutil

REQUIRED = frozenset({'ms-dotnettools.csharp', 'ms-dotnettools.csdevkit',
                      'ms-dotnettools.vscode-dotnet-runtime', 'ms-vscode.cpptools'})
PROFILE = Path('debugger/vscode-isolated-managed-v1')
SETTINGS = {
    'csharp.experimental.debug.hotReload': False,
    'csharp.debug.hotReloadOnSave': False,
    'extensions.autoCheckUpdates': False,
    'extensions.autoUpdate': False,
    'update.mode': 'none',
}
DISCONNECT_BINDING = {
    'key': 'ctrl+alt+shift+f12',
    'command': 'workbench.action.debug.disconnect',
    'when': "inDebugMode && debugType == 'coreclr'",
}


def digest(path):
    result = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            result.update(block)
    return result.hexdigest()


def below(path, root):
    path = path.resolve()
    if path == root or not path.is_relative_to(root):
        raise ValueError('Debugger output must remain strictly below the explicit Backtesting root')
    return path


def installed_bundles(root):
    found = {}
    for folder in root.iterdir():
        manifest = folder / 'package.json'
        if not folder.is_dir() or not manifest.is_file():
            continue
        data = json.loads(manifest.read_text(encoding='utf-8-sig'))
        identity = f"{data.get('publisher', '')}.{data.get('name', '')}"
        if identity not in REQUIRED:
            continue
        if folder.is_symlink() or getattr(folder, 'is_junction', lambda: False)():
            raise ValueError('Debugger extension bundles must be ordinary local directories')
        version = tuple(int(part) for part in data['version'].split('-')[0].split('.'))
        if identity not in found or version > found[identity][0]:
            found[identity] = (version, folder)
    if set(found) != REQUIRED:
        raise ValueError('All four installed C# and native debugger bundles are required')
    return [found[key][1] for key in sorted(found)]


def plan(state_root, extensions_root, code_cli, workspace):
    for path in (state_root, extensions_root, code_cli, workspace):
        if not path.is_absolute():
            raise ValueError('All debugger paths must be explicit absolute paths')
    state_root = state_root.resolve()
    extensions_root = extensions_root.resolve()
    workspace = workspace.resolve()
    code_cli = code_cli.resolve()
    if len(state_root.parts) < 3 or not code_cli.is_file() or not (workspace / '.vscode/launch.json').is_file():
        raise ValueError('A bounded Backtesting root, installed CLI and actual workspace are required')
    output = below(state_root / PROFILE, state_root)
    if output == extensions_root or output.is_relative_to(extensions_root) or extensions_root.is_relative_to(output):
        raise ValueError('The isolated profile must not overlap the existing extensions directory')
    if output == workspace or output.is_relative_to(workspace) or workspace.is_relative_to(output):
        raise ValueError('Debugger state must be outside the source workspace')
    bundles = installed_bundles(extensions_root)
    return {'Version': 1, 'Scope': 'IsolatedBacktestingDebugger_NoLaunchOrAttach',
            'StateRoot': str(state_root), 'InstalledExtensionsRoot': str(extensions_root),
            'Root': str(output), 'UserDataDirectory': str(output / 'user-data'),
            'ExtensionsDirectory': str(output / 'extensions'),
            'InstalledBundles': [str(folder) for folder in bundles],
            'Settings': SETTINGS,
            'Command': [str(code_cli), '--new-window', '--user-data-dir', str(output / 'user-data'),
                        '--extensions-dir', str(output / 'extensions'), str(workspace)],
            'ManagedAttachHelper': '_IFM: Backtesting managed worker (attach verified PID; isolated profile)',
            'UserSettingsModified': False, 'UserExtensionsModified': False, 'Launched': False}


def prepare(proposal):
    state_root = Path(proposal['StateRoot']).resolve()
    output = below(Path(proposal['Root']), state_root)
    if output != below(state_root / PROFILE, state_root):
        raise ValueError('Debugger profile must use its fixed Backtesting-owned directory')
    if output.exists():
        raise ValueError('Refusing to overwrite an existing isolated debugger profile')
    sources = []
    for folder in map(Path, proposal['InstalledBundles']):
        below(folder, Path(proposal['InstalledExtensionsRoot']).resolve())
        for path in folder.rglob('*'):
            if path.is_symlink() or getattr(path, 'is_junction', lambda: False)():
                raise ValueError('Extension bundle links are not copied')
            if path.is_file():
                sources.append((path, Path(folder.name) / path.relative_to(folder), digest(path)))
    output.mkdir(parents=True, exist_ok=False)
    settings = output / 'user-data/User/settings.json'
    settings.parent.mkdir(parents=True)
    settings.write_text(json.dumps(SETTINGS, indent=2) + '\n', encoding='utf-8')
    keybindings = settings.parent / 'keybindings.json'
    keybindings.write_text(json.dumps([DISCONNECT_BINDING], indent=2) + '\n', encoding='utf-8')
    records = []
    for source, relative, expected in sources:
        destination = below(output / 'extensions' / relative, output)
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, destination)
        if digest(destination) != expected or digest(source) != expected:
            raise ValueError('Installed debugger bundle changed while being copied')
        records.append({'Path': str(relative), 'Bytes': destination.stat().st_size, 'Sha256': expected})
    receipt = proposal | {'Prepared': True, 'SettingsSha256': digest(settings), 'CopiedFiles': records,
                          'KeybindingsSha256': digest(keybindings), 'DisconnectBinding': DISCONNECT_BINDING}
    with (output / 'receipt.json').open('x', encoding='utf-8') as stream:
        json.dump(receipt, stream, indent=2)
    return receipt


def install_disconnect_binding(state_root):
    """Add only our explicit-disconnect binding to the already owned profile.

    Never merge or overwrite an existing binding file. The command bypasses the
    generic Stop shortcut's focused-session conditional; it does not Continue,
    evaluate code, change exceptions or submit any application lifecycle action.
    """
    if not state_root.is_absolute():
        raise ValueError('The Backtesting root must be absolute')
    state_root = state_root.resolve()
    output = below(state_root / PROFILE, state_root)
    original = json.loads((output / 'receipt.json').read_text(encoding='utf-8'))
    if original.get('Root') != str(output) or original.get('Prepared') is not True:
        raise ValueError('An exact prepared Backtesting debugger profile is required')
    settings_path = below(output / 'user-data/User/settings.json', output)
    settings = json.loads(settings_path.read_text(encoding='utf-8'))
    if any(settings.get(key) is not False for key in
           ['csharp.experimental.debug.hotReload', 'csharp.debug.hotReloadOnSave']):
        raise ValueError('Both isolated Hot Reload settings must remain false')
    path = below(output / 'user-data/User/keybindings.json', output)
    expected = [DISCONNECT_BINDING]
    if path.exists():
        if json.loads(path.read_text(encoding='utf-8')) != expected:
            raise ValueError('Refusing to change an existing isolated binding file')
    else:
        with path.open('x', encoding='utf-8') as stream:
            stream.write(json.dumps(expected, indent=2) + '\n')
    receipt = {'Version': 1, 'Scope': 'OwnedExplicitDisconnectBinding_NoLaunchOrDebugAttempt',
               'Root': str(output), 'Path': str(path), 'Sha256': digest(path),
               'Binding': DISCONNECT_BINDING, 'SettingsSha256': digest(settings_path),
               'UserGlobalBindingsChanged': False, 'UserGlobalSettingsChanged': False,
               'ExceptionPolicyChanged': False, 'AnyTargetAttached': False}
    manifest = output / 'disconnect-binding-v1.json'
    if manifest.exists():
        if json.loads(manifest.read_text(encoding='utf-8')) != receipt:
            raise ValueError('The existing binding receipt differs')
    else:
        with manifest.open('x', encoding='utf-8') as stream:
            json.dump(receipt, stream, indent=2)
    return receipt


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--state-root', type=Path, default=Path('E:/IFM/Backtesting'))
    parser.add_argument('--installed-extensions', type=Path, required=True)
    parser.add_argument('--code-cli', type=Path, required=True)
    parser.add_argument('--workspace', type=Path, required=True)
    parser.add_argument('--prepare', action='store_true', help='Copy local bundles and write isolated settings; never launches Code')
    parser.add_argument('--install-disconnect-binding', action='store_true', help='Install only the explicit-disconnect keybinding in the existing isolated profile; never launches or attaches')
    args = parser.parse_args()
    result = plan(args.state_root, args.installed_extensions, args.code_cli, args.workspace)
    if args.prepare:
        result = prepare(result)
    if args.install_disconnect_binding:
        result = install_disconnect_binding(args.state_root)
    print(json.dumps({key: value for key, value in result.items() if key != 'CopiedFiles'}, indent=2))
