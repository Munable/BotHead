// Counts the fixture's decoded text and compact JSON. No model or network.
// Pass one or more station-mcp/mcp.json files. Use --raw to keep volatile values.
'use strict';
const fs = require('node:fs');
const assert = require('node:assert/strict');
const encoding = require('js-tiktoken').getEncoding('o200k_base');
const raw = process.argv.includes('--raw');
const files = process.argv.slice(2).filter(f=>f!=='--raw');
if(!files.length) throw Error('Usage: node tools/Measure-Mcp.cjs [--raw] station-mcp/mcp.json ...');
function tokens(value) {
  const text=typeof value==='string'?value:JSON.stringify(value);
  return encoding.encode(text).length;
}
// Use identical example paths, IDs, digests, check nonces and dates for each run.
// Keep counts, field names, extension, status and all natural-language text.
function standard(key,value) {
  if (raw) return value;
  if (key==='outputFolder' && typeof value==='string')
    return 'C:\\Projects\\lab\\BotHead\\'+'0123456789abcdef'.repeat(2);
  if (typeof value==='number' && value>1e12 && value<1e13) return 1777777777777;
  if (typeof value==='string' && /^[a-f0-9]{32,64}$/i.test(value))
    return '32e45e61af514002930d8c1bc1f029d7'.repeat(2).slice(0,value.length);
  if (key==='check' && typeof value==='string') return 'ab0123456789cdef'.repeat(8).slice(0,value.length);
  return value;
}
function measure(file) {
  const sample=JSON.parse(fs.readFileSync(file,'utf8'));
  assert.equal(sample.launches,0); assert.equal(sample.commits,11);
  assert.ok(sample.background>0);
  const calls={};
  for (const [tag,{name,arguments:args,text}] of Object.entries(sample.calls)) {
    const input=tokens(JSON.stringify({name,arguments:args},standard));
    const output=tokens(raw?text:JSON.stringify(JSON.parse(text),standard));
    calls[tag]={request:input,reply:output,both:input+output};
  }
  const flow=(...keys)=>keys.reduce((n,k)=>n+calls[k].both,0);
  const catalog=tokens(sample.tools), instructions=tokens(sample.instructions);
  const scenarios={
    idle:0, known:flow('submit'), discover:flow('targets','submit'), filtered:flow('target','submit'),
    status:flow('running'), stale:flow('checking'), result:flow('done'), recent:flow('recent'), ten:flow('ten'),
    stop:flow('cancel'), compute:flow('compute'), reuse:flow('list'), batch:flow('batch'),
    submitAndResult:flow('submit','done'), connect:flow('inspect','save'),
    connectWithHelp:flow(...(calls.help?['help']:[]),'inspect','save')
  };
  return {version:sample.version,operations:sample.operations,tools:sample.tools.length,
    catalog,instructions,combined:catalog+instructions,scenarios,calls};
}
const results=files.map(measure);
if(results.length>1)assert.ok(results.every(r=>r.operations===results[0].operations),'Use the same worker programs');
console.log(JSON.stringify({encoding:'o200k_base',normalized:!raw,results},null,2));
