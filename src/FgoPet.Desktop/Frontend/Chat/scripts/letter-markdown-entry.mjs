import {fromMarkdown} from 'mdast-util-from-markdown';
import {gfm} from 'micromark-extension-gfm';
import {gfmFromMarkdown} from 'mdast-util-gfm';
globalThis.LetterMarkdownParser = Object.freeze({
  parse(value) { return fromMarkdown(value, {extensions: [gfm()], mdastExtensions: [gfmFromMarkdown()]}); }
});