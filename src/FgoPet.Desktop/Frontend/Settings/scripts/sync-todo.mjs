import {copyFile, mkdir} from 'node:fs/promises';

const built = new URL('../dist-todo/', import.meta.url);
const destination = new URL('../../../../../plugins/FgoPet.Plugin.Todo/Desktop/ui/todo/shared/react/', import.meta.url);
await mkdir(destination, {recursive: true});
for (const name of ['todo-astryx.js', 'todo-astryx.css']) {
  await copyFile(new URL(name, built), new URL(name, destination));
}
console.log('Synced Todo Astryx assets to', destination.pathname);
