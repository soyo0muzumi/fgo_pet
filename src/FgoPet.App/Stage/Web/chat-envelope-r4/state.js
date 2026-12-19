'use strict';
const $ = (selector, parent = document) => parent.querySelector(selector);
const $$ = (selector, parent = document) => [...parent.querySelectorAll(selector)];
function el(tag, cls = '', text) {
  const node = document.createElement(tag);
  if (cls) node.className = cls;
  if (text != null) node.textContent = text;
  return node;
}
function action(label, name, cls = '', value = '') {
  const button = el('button', cls, label);
  button.type = 'button';
  button.dataset.act = name;
  if (value) button.dataset.value = value;
  return button;
}
const state = {
  roleId: null, roleName: '', address: '你', id: '', viewing: null, books: new Map(), roster: [],
  caps: {}, stickers: new Map(), topic: null, topicTitle: '', historyCursor: null, deleteId: null,
  revision: null, runId: null, sending: false, noticeTimer: 0
};
function makeBook(id, title = '私人信笺') {
  return { id, title, recap: '', draft: '', attachmentPoints: new Map(), updatedAtUtc: '', status: 'active', turns: [], openNotes: new Set(), request: null };
}
function current() { return state.books.get(state.id); }
function shown() { return state.books.get(state.viewing) || current(); }
function isOffline() { return !state.caps.adapter; }
function pending(book = current()) { return book?.request?.status === 'pending'; }
function working() { return !!state.runId || state.sending; }
function notify(message) {
  const output = $('#notice');
  output.textContent = message;
  clearTimeout(state.noticeTimer);
  state.noticeTimer = setTimeout(() => { output.textContent = ''; }, 4000);
}
