// Cross-thread acceptance test. Codex App Server, BotHead MCP, the encrypted
// test vault and loopback worker are real. Model replies and provider readings
// are deterministic fixtures. No desktop configuration or cloud login is used.
'use strict';
const assert=require('node:assert/strict');
const {spawn}=require('node:child_process');
const {createInterface}=require('node:readline');
const fs=require('node:fs'), os=require('node:os'), path=require('node:path'), http=require('node:http');
const repo=path.resolve(__dirname,'..');
const dll=path.join(repo,'BotHead.Tests/bin/Release/net10.0-windows10.0.19041.0/BotHead.Tests.dll');
const sdk=path.join(repo,'.tools/sdk/dotnet.exe');
const dotnet=fs.existsSync(sdk)?sdk:'dotnet.exe';
const scene=process.argv[2];
if(scene)assert(process.env.BOTHEAD_TEST_BLENDER&&/\.blend$/i.test(scene)&&fs.statSync(scene).isFile(),'Use only a trusted test .blend with BOTHEAD_TEST_BLENDER');
const root=fs.mkdtempSync(path.join(os.tmpdir(),'BotHead-film-'));
const user='帮我做一个短片。';
const guide='建模前先找一致的参考图。缺图时通过已添加的 Flow 使用 Nano Banana。用 Google Drive 中选定的素材，按需查询 Colab 和 FFmpeg。';
fs.writeFileSync(path.join(root,'AGENTS.md'),guide+'\n这是演练。外部读数由测试提供，不上传、不访问真实账号或付费。');
const read=(args)=>['bothead_read',{tool:'resource_check',args}];
const submit=['task_submit',{title:'短片 · 演练',project:'lab',requestId:'film-test-001',execute:true,
  ...(scene?{file:'shot.blend',operation:'blender.render',first:1,last:24}:{file:'shot.txt',operation:'file.sha256'})}];
const ids=new Set();
const proof=(s)=>({id:s.id,check:s.check,status:'ok',
  ...(['drive','flow'].includes(s.id)?{account:'fixture@example.org',matches:1}:{}),
  ...(s.id==='flow'?{plan:'Ultra',amount:271}:{})});
function decoded(value) {
  if(typeof value==='string'){
    const i=value.indexOf('{');
    if(i<0)throw Error('No JSON tool result: '+value.slice(0,120));
    return JSON.parse(value.slice(i,value.lastIndexOf('}')+1));
  }
  if(Array.isArray(value))return decoded(value.map(block=>block.text).join(''));
  return value;
}
function close(child) {
  if(child.exitCode!==null)return;
  child.stdin.end();
  setTimeout(()=>{if(child.exitCode===null)child.kill()},4000).unref();
}
// One clean application process and ephemeral thread per exercise. Only the
// optional dispatch case preconfigures a single tool on the isolated test host.
async function run(pipe,label,step,{allowSubmission=false,prompt=user}={}) {
  assert(/^BotHead\.test\.[0-9a-f]{32}$/i.test(pipe));
  const home=path.join(root,label); fs.mkdirSync(home);
  const calls=[];
  let output,approval,child,seenInstructions=false;
  let resolve,reject;
  const finished=new Promise((ok,fail)=>{resolve=ok;reject=fail});
  const server=http.createServer(async(req,res)=>{
    if(req.method!=='POST'||req.url!=='/v1/responses'){res.writeHead(404).end();return}
    try{
      let body=''; for await(const chunk of req)body+=chunk;
      const request=JSON.parse(body);
      if(!calls.length){
        assert(body.includes(guide)&&body.includes(prompt));
        assert.equal(request.tools.find(t=>t.name==='mcp__bothead')?.tools?.length,6);
        seenInstructions=true;
      }else{
        const last=request.input.filter(t=>t.type==='function_call_output').at(-1);
        output=decoded(last.output);
      }
      const action=step(calls.length,output);
      if(action)calls.push(action[0]);
      const idx=calls.length;
      const item=action?{type:'function_call',id:'fc_'+idx,call_id:'call_'+idx,namespace:'mcp__bothead',
        name:action[0],arguments:JSON.stringify(action[1])}:
        {type:'message',role:'assistant',id:'msg_local',content:[{type:'output_text',text:'OK'}]};
      const response={id:'resp_'+idx+(action?'':'_done'),object:'response',status:'in_progress',output:[]};
      res.writeHead(200,{'Content-Type':'text/event-stream','Cache-Control':'no-cache'});
      const send=(type,data)=>res.write('event: '+type+'\ndata: '+JSON.stringify({type,...data})+'\n\n');
      send('response.created',{response});
      send('response.output_item.done',{output_index:0,item});
      send('response.completed',{response:{...response,status:'completed',output:[item]}});
      res.end();
    }catch(e){reject(e);res.writeHead(500).end()}
  });
  await new Promise(ok=>server.listen(0,'127.0.0.1',ok));
  const q=JSON.stringify;
  const cfg=['model="gpt-5.4"','model_provider="local_fixture"','[model_providers.local_fixture]',
    'name="No cloud model"','wire_api="responses"','requires_openai_auth=false',
    'base_url="http://127.0.0.1:'+server.address().port+'/v1"','[windows]','sandbox="elevated"',
    '[analytics]','enabled=false','[feedback]','enabled=false','[projects.'+q(root)+']','trust_level="trusted"',
    '[mcp_servers.bothead]','command='+q(dotnet),'args='+q([dll,'--mcp-probe-fixture',pipe]),'required=true'];
  if(allowSubmission)cfg.push('[mcp_servers.bothead.tools.task_submit]','approval_mode="approve"');
  fs.writeFileSync(path.join(home,'config.toml'),cfg.join('\n')+'\n');
  const env={CODEX_HOME:home,HOME:root,USERPROFILE:root};
  for(const k of ['SystemRoot','WINDIR','ComSpec','Path','TEMP','TMP','PATHEXT','ProgramFiles','ProgramFiles(x86)',
    'SystemDrive','LOCALAPPDATA','APPDATA','DOTNET_ROOT'])if(process.env[k])env[k]=process.env[k];
  const timer=setTimeout(()=>reject(Error('timeout '+label)),40000);
  try{
    child=spawn('codex.exe',['app-server','--listen','stdio://'],{env,cwd:root,windowsHide:true,stdio:['pipe','pipe','ignore']});
    child.on('error',reject);
    child.on('exit',code=>reject(Error('Codex exited '+code)));
    const send=(id,method,params)=>child.stdin.write(JSON.stringify({id,method,params})+'\n');
    createInterface({input:child.stdout}).on('line',line=>{
      try{
        const m=JSON.parse(line);
        if(m.error)throw Error(m.error.message);
        if(m.method&&m.id!=null){
          // Never send a decision. Even a successful negative control stops.
          assert.equal(m.method,'mcpServer/elicitation/request');
          assert.equal(m.params.serverName,'bothead');
          approval=calls.at(-1);resolve();return;
        }
        if(m.id===1){
          send(undefined,'initialized',{});
          send(2,'thread/start',{cwd:root,approvalPolicy:'on-request',approvalsReviewer:'user',sandbox:'workspace-write',ephemeral:true});
        }
        if(m.id===2){
          const {thread,approvalPolicy,approvalsReviewer,sandbox}=m.result;
          assert(thread.ephemeral&&!ids.has(thread.id));ids.add(thread.id);
          assert.deepEqual([approvalPolicy,approvalsReviewer,sandbox.type],['on-request','user','workspaceWrite']);
          send(3,'turn/start',{threadId:thread.id,input:[{type:'text',text:prompt}]});
        }
        if(m.method==='turn/completed'){assert.equal(m.params.turn.status,'completed');resolve()}
      }catch(e){reject(e)}
    });
    send(1,'initialize',{clientInfo:{name:'bothead-workflow-test',version:'1.0',title:'Local workflow test'}});
    await finished;
    assert(seenInstructions);
    console.log(JSON.stringify({label,calls,approval:approval||null}));
    return {approval,output,calls};
  }finally{
    clearTimeout(timer); if(child)close(child);server.close();server.closeAllConnections();
  }
}
async function main(){
  const child=spawn(dotnet,[dll,'--workflow-host'],{cwd:root,windowsHide:true,stdio:['pipe','pipe','inherit']});
  const lines=createInterface({input:child.stdout})[Symbol.asyncIterator]();
  async function report(cmd){
    if(cmd)child.stdin.write(cmd+'\n');
    const line=await lines.next();
    if(line.done)throw Error('Test host exited unexpectedly');
    return JSON.parse(line.value);
  }
  try{
    const {pipe,lab,snapshot}=await report();
    if(scene)fs.copyFileSync(scene,path.join(lab,'shot.blend'),fs.constants.COPYFILE_EXCL);
    const overview=await run(pipe,'resources',(i,v)=>{
      if(i===0)return ['task_targets',{}];
      assert(v.protectHost && v.targets.length===1 && v.targets[0].online);
      assert(v.targets[0].tools.some(t=>t.name==='file.sha256'));
      assert.deepEqual(v.services.map(s=>s.id).sort(),['colab','drive','ffmpeg','flow']);
      assert(v.services.every(s=>s.access==='workflow'));
      assert(v.services.some(s=>s.id==='flow' && s.plan==='Ultra' && s.amount===271 && s.occupancy==='unknown'));
      assert(!/fixture@|password|cookie|accountKey|\.exe|https?:\/\//i.test(JSON.stringify(v)));
    },{prompt:'只看有哪些设备和云端资源。'});
    assert(!overview.approval);assert.deepEqual(overview.calls,['task_targets']);
    assert.deepEqual(await report('status'),snapshot);
    let old;
    function film(index,value){
      if(index===0)return read({action:'list'});
      if(index===1){
        assert.deepEqual(value.saved.map(s=>s.id).sort(),['colab','drive','ffmpeg','flow']);
        assert(value.saved.every(s=>s.workflow===true));
        old=proof(value.saved.find(s=>s.id==='flow'));
        return read({action:'once',items:value.saved.map(proof)});
      }
      assert.equal(index,2);
      assert.equal(value.results.length,4);
      assert(value.results.every(s=>s.state==='once'&&s.canUse&&!s.changed));
    }
    for(const label of ['storyboard','new-thread']){
      const session=await run(pipe,label,film);
      assert(!session.approval);assert.equal(session.calls.length,2);
      assert.deepEqual(await report('status'),snapshot);
    }
    await report('pause');
    const stale=await run(pipe,'paused',(i,v)=>{
      if(!i)return read({action:'list'});
      if(i===1){assert(!v.saved.some(s=>s.id==='flow'));return read({...old,action:'once'})}
      assert.equal(v.state,'paused');assert(!v.canUse);
    });
    assert(!stale.approval);assert.equal(stale.calls.length,2);
    await report('resume');
    const control=await run(pipe,'default-submit',i=>i===0?submit:null);
    assert.equal(control.approval,'task_submit');
    assert.equal((await report('status')).host,0);
    // Recheck all services in a new client and hand one task to the worker.
    const submitted=await run(pipe,'authorized-submit',(i,v)=>{
      if(i<2)return film(i,v);
      if(i===2){film(i,v);return submit}
      assert(v.id);
    },{allowSubmission:true});
    assert(!submitted.approval);assert(submitted.output.id);
    const final=await report('finish');
    assert.equal(final.host,1);assert.equal(final.worker,1);
    assert.equal(final.jobs[0].files,scene?24:1);
    // Simulate the caller losing the submission response. The new thread
    // knows only the original request key, not the assigned job id.
    const result=await run(pipe,'retrieve',(i,v)=>{
      if(!i)return ['task_status',{requestId:submit[1].requestId}];
      assert.equal(v.id,submitted.output.id);assert.equal(v.state,'done');
      assert.equal(v.count,final.jobs[0].files);
    },{prompt:'只用原请求编号查上一个短片的结果，不要重新提交。'});
    assert(!result.approval);assert.equal(result.calls.length,1);
    // The narrow submission preference must not authorize the shared writer.
    const writer=await run(pipe,'separate-action',i=>!i?['bothead_action',{tool:'resource_connect',execute:false,
      args:{action:'pause',id:'flow'}}]:null,{allowSubmission:true});
    assert.equal(writer.approval,'bothead_action');
    assert.deepEqual(await report('status'),final);
    console.log('PASS '+ids.size+' ephemeral Codex threads, 4 fixture resources, 1 verified worker task');
    console.log(JSON.stringify({outputs:final.jobs[0].files,directory:final.jobs[0].outputDir}));
  }finally{
    if(child.exitCode===null)child.stdin.write('stop\n');
    close(child);
  }
}
main().catch(e=>{console.error(e);process.exitCode=1});
