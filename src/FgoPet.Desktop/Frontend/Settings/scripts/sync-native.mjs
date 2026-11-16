import {copyFile, mkdir} from 'node:fs/promises';

const built = new URL('../dist-native/', import.meta.url);
const destination = new URL('../../../Shell/Desktop/ui/settings/root/react/', import.meta.url);
await mkdir(destination, {recursive: true});
for (const name of ['settings.js', 'settings.css']) {
  await copyFile(new URL(name, built), new URL(name, destination));
}
