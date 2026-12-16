"""Add the reviewed local D10 close-and-stand frames to the personal data pack."""
import argparse
import base64
import hashlib
import io
import json
from pathlib import Path
import zipfile

BASE = 'f6c29e5b7133aa287b9753c0a47150fcaf6410ef7e95defade18fcae495936cb'
RISE = 'bdbea4455810db4999da975fa2e3bfd9bb61f640e456b46efc003f99195e7aaa'


def encode(document):
    return json.dumps(document, ensure_ascii=False, separators=(',', ':')).encode('utf-8')


def build(base, directory, output):
    source = base.read_bytes()
    if hashlib.sha256(source).hexdigest() != BASE:
        raise ValueError('Expected the reviewed personal 1.0.10 pack')
    frames = [(directory / f'clip-{i:03d}.png').read_bytes() for i in range(1, 90, 2)]
    if hashlib.sha256(b''.join(frames)).hexdigest() != RISE:
        raise ValueError('Unexpected D10 sequence')
    with zipfile.ZipFile(io.BytesIO(source)) as archive:
        entries = {name: archive.read(name) for name in archive.namelist()}
    package = json.loads(entries['package.json'])
    stage = package['stage']['chibi']
    data = json.loads(entries[stage['path']])
    clip = data['clips']['write']
    first = len(clip['frames']) + 1
    for i, png in enumerate(frames, first):
        clip['frames'].append({'index': i})
        data['clipPngUris']['write'][str(i)] = 'data:image/png;base64,' + base64.b64encode(png).decode('ascii')
    count = len(clip['frames'])
    clip['output']['frame_count'] = count
    clip['segments']['rise'] = {'start_frame': first, 'end_frame': count, 'playback': 'once'}
    raw = encode(data)
    if len(raw) > 64 * 1024 * 1024:
        raise ValueError('Stage exceeds the runtime limit')
    entries[stage['path']] = raw
    stage['sha256'] = hashlib.sha256(raw).hexdigest()
    package['package_version'] = '1.0.11'
    entries['package.json'] = encode(package)
    with zipfile.ZipFile(output, 'x') as result:
        for name, content in entries.items():
            item = zipfile.ZipInfo(name)
            item.create_system = 0
            result.writestr(item, content, compress_type=zipfile.ZIP_DEFLATED)
    print(hashlib.sha256(output.read_bytes()).hexdigest().upper())


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ('base', 'directory', 'output'):
        parser.add_argument(arg, type=Path)
    build(**vars(parser.parse_args()))
