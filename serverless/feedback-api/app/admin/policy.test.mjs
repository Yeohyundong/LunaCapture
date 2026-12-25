import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { adminAccess, handleDelete, loadInbox, pageNumber } from './policy.mjs';
const owner = {userId:'trusted-sites-identity',email:'owner@example.com'};
const ownerHash = createHash('sha256').update(owner.email).digest('hex');
test('administrator requires a signed-in identity and exact owner email',async()=>{
  assert.equal(await adminAccess(null, ownerHash),'anonymous');
  assert.equal(await adminAccess({email:owner.email}, ownerHash),'anonymous');
  assert.equal(await adminAccess({userId:'someone',email:'someone@example.com'}, ownerHash),'denied');
  assert.equal(await adminAccess({...owner,email:'owner@example.com.attacker.example'}, ownerHash),'denied');
  assert.equal(await adminAccess(owner),'denied');
  assert.equal(await adminAccess(owner, ownerHash),'allowed');
  assert.equal(await adminAccess({...owner,email:'Owner@Example.com'}, ownerHash),'allowed');
});
test('unauthorized users never reach database queries',async()=>{
  const db = {prepare(){throw Error('must not query');}};
  assert.equal((await loadInbox(null,db)).access,'anonymous');
  assert.equal((await loadInbox({userId:'someone',email:'other@example.com'},db)).access,'denied');
});
test('pagination rejects injection and keeps queries bounded',async()=>{
  for(const value of ['0','-1','1;DROP TABLE feedback','99999',['2'],undefined]) assert.equal(pageNumber(value),1);
  assert.equal(pageNumber('999'),400);
  assert.equal(pageNumber('2'),2);
  const queries = [];
  const db = {prepare(sql) {queries.push(sql);return {async first(){return {total:30};},bind(offset){assert.equal(offset,25);return {async all(){return {results:[{id:'test',content:'<script>alert(1)</script>'}]};}};}};}};
  const inbox = await loadInbox(owner,db,2,ownerHash);
  assert.equal(inbox.total,30); assert.equal(inbox.rows.length,1);
  assert.ok(queries[1].includes('ORDER BY created DESC, id DESC LIMIT 25 OFFSET ?'));
});
test('delete needs the owner, a same-origin form and a valid id',async()=>{
  const deleted = [];
  const db = {prepare(sql){assert.equal(sql,'DELETE FROM feedback WHERE id = ?');return {bind(id){return {async run(){deleted.push(id);}};}};}};
  const id = 'a'.repeat(32);
  const send = (user, fields={id}, site='same-origin') => handleDelete(new Request('https://example.com/admin/delete',{method:'POST',headers:site?{'sec-fetch-site':site}:{},body:new URLSearchParams(fields)}),user,db,ownerHash);
  assert.equal((await send(null)).status,403);
  assert.equal((await send({userId:'someone',email:'other@example.com'})).status,403);
  assert.equal((await send(owner,{id},'cross-site')).status,403);
  assert.equal((await send(owner,{id},null)).status,403);
  assert.equal((await send(owner,{id:"' OR 1=1"})).status,400);
  assert.deepEqual(deleted,[]);
  const done = await send(owner,{id,page:'2'});
  assert.equal(done.status,303); assert.equal(done.headers.get('location'),'/admin?page=2');
  assert.equal((await send(owner,{id,page:'//evil.example'})).headers.get('location'),'/admin');
  assert.deepEqual(deleted,[id,id]);
});
