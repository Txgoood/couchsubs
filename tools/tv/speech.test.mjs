// SPDX-License-Identifier: AGPL-3.0-only
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';

const source = readFileSync(new URL('../../tv-webos/app.js', import.meta.url), 'utf8');
const players = [], reports = [];
const context = vm.createContext({
  server: 'http://test', diag: {}, noteError() {}, renderDiag() {}, setTimeout() {}, clearTimeout() {},
  Audio: class {
    constructor() { players.push(this); }
    play() { return {catch: reject => { this.fail = reject; }}; }
    pause() { this.paused = true; }
    removeAttribute() {}
    load() {}
  },
  XMLHttpRequest: class {
    open(method, url) { assert.equal(method, 'POST'); this.url = url; }
    send() { reports.push(this.url.split('/').slice(-2).join('/')); }
  }
});
vm.runInContext(source.slice(source.indexOf('var speech = null'), source.indexOf('// --- Bilgisayarı ağda bulma')), context);
context.preloadSpeech('one.wav');
context.playSpeech('one.wav', 'one');
assert.equal(players.length, 1);
players[0].onplaying();
const staleEnd = players[0].onended;
context.preloadSpeech('two.wav');
players[0].onended();
context.playSpeech('two.wav', 'two');
staleEnd();
players[0].fail();
assert.equal(players.length, 2);
assert.equal(players[1].paused, undefined);
players[1].fail();
assert.deepEqual(reports, ['one/loading', 'one/playing', 'one/ended', 'two/loading', 'two/blocked']);
context.playSpeech('old.wav');
players[2].onplaying();
players[2].onended();
assert.equal(reports.length, 5);
context.playSpeech('three.wav', 'three');
players[3].onerror();
assert.equal(reports.at(-1), 'three/error');
console.log('TV preload, playback, failure, legacy and stale events passed');
