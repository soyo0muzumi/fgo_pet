"""Build the two Windows distributions from the validated, role-free publish tree."""
import argparse
import hashlib
import os
import re
from pathlib import Path
import subprocess
import uuid
import xml.etree.ElementTree as ET
from zipfile import ZipFile, ZIP_DEFLATED

INSTALLER = Path(__file__).resolve().parents[2] / 'installer' / 'Mash.Installer'
NAMESPACE = uuid.UUID('c9f75115-0852-4795-b84a-05feF17a9f45')


def harvest(root, output):
    """Stable component identities across upgrades, including nested web and adapter assets."""
    wix = ET.Element('Wix', xmlns='http://wixtoolset.org/schemas/v4/wxs')
    fragment = ET.SubElement(wix, 'Fragment')
    group = ET.SubElement(fragment, 'ComponentGroup', Id='MashFiles')
    base = ET.SubElement(fragment, 'DirectoryRef', Id='MashInstall')
    dirs = {root: base}
    cleaned = set()
    files = []
    for path in sorted(root.rglob('*')):
        relative = path.relative_to(root).as_posix()
        if (path.is_symlink() or (path.stat().st_file_attributes & 0x400)
                or any(part.lower() in {'data', 'role-packs', 'profile', '__pycache__'}
                       for part in path.relative_to(root).parts)
                or path.suffix.lower() in {'.fgopetpack', '.db', '.sqlite', '.pdb', '.log', '.pyc'}):
            raise ValueError('Unexpected personal package entry')
        key = uuid.uuid5(NAMESPACE, relative.lower())
        folder = dirs[path.parent]
        if path.is_dir():
            dirs[path] = ET.SubElement(folder, 'Directory', Id='d'+key.hex, Name=path.name)
            continue
        files.append((path, relative))
        component = ET.SubElement(folder, 'Component', Id='c'+key.hex, Guid=str(key))
        ET.SubElement(component, 'File', Id='f'+key.hex, Source=str(path), Name=path.name)
        ET.SubElement(component, 'RegistryValue', Root='HKCU', Key=r'Software\MashDesktop\Installer',
                      Name=key.hex, Type='integer', Value='1', KeyPath='yes')
        parent = path.parent
        while parent in dirs and parent not in cleaned:
            label = dirs[parent].get('Id')
            ET.SubElement(component, 'RemoveFolder', Id='r'+label, Directory=label, On='uninstall')
            cleaned.add(parent)
            parent = parent.parent
        ET.SubElement(group, 'ComponentRef', Id='c'+key.hex)
    ET.indent(wix)
    ET.ElementTree(wix).write(output, encoding='utf-8', xml_declaration=True)
    return files


def build(root, destination, version="0.99.4", native_msi_only=False):
    if not re.fullmatch(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)", version):
        raise ValueError("Expected a three-part MSI version")
    major, minor, build_number = map(int, version.split("."))
    if major > 255 or minor > 255 or build_number > 65535:
        raise ValueError("MSI version is out of range")
    if not (root/'Mash.exe').is_file() or any((destination/name).exists() for name in ('Mash-Setup.exe','Mash-Setup.msi','Mash-Portable-win-x64.zip')):
        raise ValueError('Expected a freshly validated Mash publish tree')
    work = root.parent / 'installer'
    work.mkdir()
    source = work / 'Files.wxs'
    files = harvest(root, source)
    msi = work / 'Mash.msi'
    subprocess.run(['wix.exe', 'build', INSTALLER/'Package.wxs', source, '-arch', 'x64',
                    '-d', 'ProductVersion='+version, '-intermediateFolder', work/'obj',
                    '-o', msi], cwd=work, check=True)
    if not native_msi_only:
        compiler = Path(os.environ['SystemRoot']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
        setup = work/'Mash-Setup.exe'
        version_cs = work/'SetupVersion.cs'
        version_cs.write_text(f'[assembly: System.Reflection.AssemblyVersion("{version}.0")]\n'
                              f'[assembly: System.Reflection.AssemblyFileVersion("{version}.0")]\n',
                              encoding='ascii')
        subprocess.run([compiler, '/nologo', '/target:winexe', '/platform:x64', '/optimize+',
                        '/warnaserror+', '/codepage:65001', '/reference:System.Windows.Forms.dll',
                        '/resource:Mash.msi,Mash.msi', '/out:Mash-Setup.exe', INSTALLER/'Setup.cs', version_cs],
                       cwd=work, check=True)
    archive = work/'Mash-Portable-win-x64.zip'
    with ZipFile(archive, 'x', ZIP_DEFLATED, compresslevel=2) as z:
        for path, name in files:
            target = 'Mash-Portable.exe' if name == 'Mash.exe' else name
            z.write(path, 'MashDesktop/'+target)
    with ZipFile(archive) as z:
        if len(z.namelist()) != len(files) or z.testzip() is not None:
            raise ValueError('Portable archive validation failed')
    msi_hash = hashlib.sha256(msi.read_bytes()).hexdigest()
    archive.rename(destination/archive.name)
    if native_msi_only:
        msi.rename(destination/'Mash-Setup.msi')
    else:
        setup.rename(destination/setup.name)
    print('Verified file count', len(files), 'MSI SHA256', msi_hash)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root', type=Path)
    parser.add_argument('destination', type=Path)
    parser.add_argument('--version', default='0.99.4')
    parser.add_argument('--native-msi-only', action='store_true', help='Emit the native MSI instead of the legacy bootstrapper')
    args = parser.parse_args()
    build(args.root.resolve(strict=True), args.destination.resolve(strict=True), args.version, args.native_msi_only)
