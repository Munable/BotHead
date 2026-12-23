// Optional Windows developer check. Count only BotHead's tool definitions in
// one CLI request. The loopback provider always returns text, never a tool call.
// No existing Codex profile, account or project is needed.
'use strict';
const fs=require('node:fs');
const path=require('node:path');
const os=require('node:os');
const http=require('node:http');
const {spawn}=require('node:child_process');
const enc=require('js-tiktoken').getEncoding('o200k_base');
const files=process.argv.slice(2).map(f=>path.resolve(f));
if(files.length<1 || files.length>2 || files.some(f=>path.basename(f).toLowerCase()!=='bothead.exe'||!fs.statSync(f).isFile()))
  throw Error('Usage: node tools/Measure-Codex.cjs <BotHead.exe> [additional resource BotHead.exe]');
const root=fs.mkdtempSync(path.join(os.tmpdir(),'BotHead-cli-test-'));
const home=path.join(root,'profile');
fs.mkdirSync(home);
let observation;
const server=http.createServer(async (req,res)=>{
  if(req.method!=='POST' || req.url!=='/v1/responses') {res.writeHead(404).end();return;}
  try {
    let body='';
    for await(const chunk of req) body+=chunk;
    const tools=JSON.parse(body).tools.filter(t=>t.name==='mcp__bothead'||t.name==='mcp__bothead_resources');
    observation={encoding:'o200k_base',tools:tools.map(t=>({name:t.name,count:t.tools?.length})),
      tokens:enc.encode(JSON.stringify(tools)).length};
    const item={type:'message',id:'msg_local',role:'assistant',content:[{type:'output_text',text:'TEST_OK'}]};
    const response={id:'resp_local',object:'response',status:'in_progress',output:[]};
    res.writeHead(200,{'Content-Type':'text/event-stream','Cache-Control':'no-cache'});
    const send=(type,data)=>res.write('event: '+type+'\ndata: '+JSON.stringify({type,...data})+'\n\n');
    send('response.created',{response});
    send('response.output_item.done',{output_index:0,item});
    send('response.completed',{response:{...response,status:'completed',output:[item]}});
    res.end();
  } catch { res.writeHead(500).end(); }
});
server.listen(0,'127.0.0.1',()=>{
  const quote=JSON.stringify;
  const cfg=['model="gpt-5.4"','model_provider="loopback_test"','[model_providers.loopback_test]',
    'name="Local test"','wire_api="responses"','requires_openai_auth=false',
    'base_url="http://127.0.0.1:'+server.address().port+'/v1"',
    '[analytics]','enabled=false','[feedback]','enabled=false',
    '[projects.'+quote(root)+']','trust_level="trusted"'];
  files.forEach((file,i)=>cfg.push(i?'[mcp_servers.bothead-resources]':'[mcp_servers.bothead]',
    'command='+quote(file),'args=['+quote(i?'--resource-mcp':'--mcp')+']','required=true'));
  fs.writeFileSync(path.join(home,'config.toml'),cfg.join('\n')+'\n');
  const env={CODEX_HOME:home,HOME:root,USERPROFILE:root};
  for(const k of ['SystemRoot','WINDIR','ComSpec','Path','TEMP','TMP','PATHEXT','ProgramFiles',
    'ProgramFiles(x86)','SystemDrive','LOCALAPPDATA','APPDATA'])if(process.env[k])env[k]=process.env[k];
  const child=spawn('codex.exe',['exec','--no-subagents','--ephemeral','--skip-git-repo-check','--sandbox',
    'read-only','--color','never','Say hello.'],{env,cwd:root,windowsHide:true,stdio:'ignore',timeout:45000});
  child.on('error',e=>console.error('Codex CLI could not start:',e.code));
  child.once('close',code=>{
    server.close();
    if(code!==0 || observation?.tools.length!==files.length || !observation.tools.every(t=>t.count>0)){
      console.error('Expected BotHead namespaces missing or CLI test failed. Check codex.exe and the paths.');
      process.exitCode=1;
    } else console.log(JSON.stringify(observation));
  });
});
