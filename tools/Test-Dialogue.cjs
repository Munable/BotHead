// Local integration test for an already registered BotHead MCP server.
// No model turns, client reconfiguration, task submission or automatic approvals.
// Pass 'bothead' for a Station host, 'bothead-resources' for the Studio alias.
'use strict';
const {spawn}=require('node:child_process');
const {createInterface}=require('node:readline');
const assert=require('node:assert/strict');
function localCodex() {
 const child=spawn('codex',['app-server','--listen','stdio://'],{stdio:['pipe','pipe','pipe'],windowsHide:true});
 const pending=new Map();let seq=0,stopping=false,blocker=null;
 const safe=s=>String(s).replace(/\S+@\S+/g,'[private]').slice(0,160);
 const finish=e=>{for(const {reject} of pending.values())reject(e);pending.clear()};
 child.stderr.resume();
 child.on('error',e=>finish(Error(safe(e.message))));
 child.on('exit',code=>{if(!stopping)finish(Error('app-server exit '+code))});
 const lines=createInterface({input:child.stdout,crlfDelay:Infinity});
 function close(){
  if(stopping)return;stopping=true;child.stdin.end();
  const guard=setTimeout(()=>{if(child.exitCode===null)child.kill()},6000);
  guard.unref();
 }
 lines.on('line',s=>{
  let m;try{m=JSON.parse(s)}catch{return}
  if(m.method){
   if(m.id!=null){
    blocker=Error('Host requests user input. Stopped without approving: '+safe(m.method));
    finish(blocker);close();
   }
   return;
  }
  const q=pending.get(m.id);if(!q)return;
  pending.delete(m.id);
  if(m.error)q.reject(Error(q.method+' '+m.error.code+' '+safe(m.error.message)));else q.resolve(m.result);
 });
 function send(method,params,notification=false){
  if(blocker)throw blocker;
  if(stopping)throw Error('client closed');
  if(notification){child.stdin.write(JSON.stringify({method,params})+'\n');return}
  const id=++seq;
  return new Promise((resolve,reject)=>{
   const timer=setTimeout(()=>{pending.delete(id);reject(Error('timeout '+method))},65000);
   pending.set(id,{method,resolve:v=>{clearTimeout(timer);resolve(v)},reject:e=>{clearTimeout(timer);reject(e)}});
   child.stdin.write(JSON.stringify({id,method,params})+'\n');
  });
 }
 async function start(){
  const r=await send('initialize',{clientInfo:{name:'bothead-local-check',version:'1.0.0',title:'BotHead local compatibility check'}});
  send('initialized',{},true);
  return r;
 }
 async function session(server){
  if(!['bothead-resources','bothead'].includes(server))throw Error('BotHead only');
  const r=await send('thread/start',{cwd:process.cwd(),ephemeral:true});
  const {id:threadId,ephemeral}=r.thread;
  assert.equal(ephemeral,true);
  const all=await send('mcpServerStatus/list',{serverName:server,threadId,detail:'toolsAndAuthOnly'});
  const entry=all.data.find(t=>t.name===server);
  const names=Object.keys(entry?.tools||{});
  if(!names.length)throw Error('No registered tools in '+server);
  async function call(tool,args){
    const compact=names.includes('bothead_read');
    if((!compact&&!names.includes(tool))||!(tool==='resource_check'&&['list','inspect','once'].includes(args.action)||tool==='resource_find'))
      throw Error('Expected a BotHead read-only tool');
    const res=await send('mcpServer/tool/call',{server,threadId,tool:compact?'bothead_read':tool,
      arguments:compact?{tool,args}:args});
    if(res.isError)throw Error(tool+' '+safe(res.content[0].text));
    return res.structuredContent??JSON.parse(res.content[0].text);
  }
  return {threadId,names,call};
 }
 return {start,session,close};
}
module.exports={localCodex};
async function smoke(){
 const server=process.argv[2]||'bothead';
 const codex=localCodex();
 try{
  await codex.start();
  let old;
  for(const n of [1,2]){
   const x=await codex.session(server);
   console.log('Temporary Codex thread',n,'tools',x.names.length,'compact',x.names.includes('bothead_read'));
   if(old)assert.notEqual(old.id,x.threadId);
   const saved=await x.call('resource_check',{action:'list'});
   const selected=saved.saved.filter(s=>['flow','drive','colab'].includes(s.id));
   console.log('Stock links',selected.map(s=>[s.id,s.via,s.accountBound]));
   const options=selected.map(s=>[s.id,s.lastChecked,s.via,s.accountBound]);
   if(old)assert.deepEqual(old.options,options);
   for(const [id,kind,label] of [['flow','video','Flow'],['drive','storage','Google Drive'],['colab','compute','Colab']]){
     if(!selected.some(s=>s.id===id))continue;
     const value=await x.call('resource_find',{kind,label,allowOnline:true});
     console.log('find',id,value.status,value.connection?.id===id,!!value.requiresReview);
   }
   old={id:x.threadId,options};
  }
  console.log('PASS two independent temporary Codex threads; no model turn, no settings changed');
 }finally{codex.close()}
}
if(require.main===module)smoke().catch(e=>{console.error(e.message);process.exitCode=1});
