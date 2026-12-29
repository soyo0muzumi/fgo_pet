'use strict';

// Parse only message text. The AST is rendered using DOM APIs; no HTML, remote
// images, scriptable URLs or model-provided attributes enter the letter surface.
function appendLetterMarkdown(target, content) {
  let root;
  try { root = LetterMarkdownParser.parse(String(content ?? '')); }
  catch (_) { target.append(document.createTextNode(String(content ?? ''))); return; }
  const definitions = new Map();
  for (const node of root.children || []) if (node.type === 'definition')
    definitions.set(node.identifier, node);
  const text = value => document.createTextNode(String(value ?? ''));
  const make = (tag, cls) => {
    const element = document.createElement(tag);
    if (cls) element.className = cls;
    return element;
  };
  const safeUrl = url => {
    try {
      if (typeof url !== 'string' || url.length > 2048 || /[\u0000-\u001f\u007f]/.test(url)) return '';
      const parsed = new URL(url);
      return ['http:', 'https:'].includes(parsed.protocol) && !parsed.username && !parsed.password &&
        !parsed.hostname.endsWith('.fgopet.invalid') && parsed.href.length <= 2048 ? parsed.href : '';
    } catch (_) { return ''; }
  };
  function render(node, parent, depth = 0) {
    if (!node || depth > 64) return;
    const appendChildren = element => {
      for (const child of node.children || []) render(child, element, depth + 1);
      return element;
    };
    let element;
    switch (node.type) {
      case 'root': appendChildren(parent); return;
      case 'text': case 'html': parent.append(text(node.value)); return;
      case 'paragraph': element = make('p'); break;
      case 'heading': element = make('h' + Math.max(1, Math.min(6, node.depth || 1))); break;
      case 'strong': element = make('strong'); break;
      case 'emphasis': element = make('em'); break;
      case 'delete': element = make('s'); break;
      case 'inlineCode': element = make('code'); element.append(text(node.value)); parent.append(element); return;
      case 'code':
        element = make('pre', 'letter-code-block');
        const code = make('code'); code.append(text(node.value)); element.append(code);
        parent.append(element); return;
      case 'break': parent.append(make('br')); return;
      case 'thematicBreak': parent.append(make('hr')); return;
      case 'blockquote': element = make('blockquote'); break;
      case 'list':
        element = make(node.ordered ? 'ol' : 'ul');
        if (node.ordered && Number.isSafeInteger(node.start) && node.start >= 1) element.start = node.start;
        break;
      case 'listItem':
        element = make('li');
        if (node.checked != null) element.append(text(node.checked ? '☑ ' : '☐ '));
        break;
      case 'table':
        element = make('div', 'letter-md-table-scroll');
        const table = make('table');
        for (const [i, row] of (node.children || []).entries()) {
          const section = make(i === 0 ? 'thead' : 'tbody');
          const tr = make('tr');
          for (const cell of row.children || []) {
            const td = make(i === 0 ? 'th' : 'td');
            for (const child of cell.children || []) render(child, td, depth + 1);
            tr.append(td);
          }
          section.append(tr); table.append(section);
        }
        element.append(table); parent.append(element); return;
      case 'link': case 'linkReference': {
        const definition = node.type === 'link' ? node : definitions.get(node.identifier);
        const url = safeUrl(definition?.url);
        // The native host intercepts only trusted user clicks, validates the
        // URL again, and opens the user's browser instead of navigating here.
        element = make(url ? 'a' : 'span', url ? 'letter-md-link' : '');
        if (url) {
          element.href = url;
          element.title = url;
          element.rel = 'noopener noreferrer';
        }
        appendChildren(element);
        if (url && !element.textContent) element.append(text(url));
        parent.append(element); return;
      }
      case 'image': case 'imageReference': {
        const url = safeUrl(node.url || definitions.get(node.identifier)?.url);
        parent.append(text(node.alt || '图片'));
        if (url) parent.append(text(' (' + url + ')'));
        return;
      }
      case 'definition': return;
      case 'footnoteReference': parent.append(text('[' + node.identifier + ']')); return;
      case 'footnoteDefinition': element = make('div', 'letter-md-footnote'); element.append(text('[' + node.identifier + '] ')); break;
      default: appendChildren(parent); return;
    }
    parent.append(appendChildren(element));
  }
  render(root, target);
}
