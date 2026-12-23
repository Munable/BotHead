// Offline contract checks for the shipped executable. Parameter help is local.
// All other calls must fail before pipe access. No account or peer is needed.
"use strict";
const assert = require("node:assert/strict");
const path = require("node:path");
const { spawnSync } = require("node:child_process");
const exe=path.resolve(process.argv[2] || path.join(__dirname,"..","dist","BotHead.exe"));
const resources=["resource_find","resource_use","resource_check","resource_connect"];
const tasks=["task_targets","task_submit","task_history","task_status","task_cancel"];
const advanced=resources;
const actions=["resource_connect","resource_use"];
function probe(mode) {
    const alias=mode==="--resource-mcp", compact=mode==="--mcp";
    const requests=[];
    const add=(method,params={})=>requests.push({jsonrpc:"2.0",id:requests.length+1,method,params});
    const call=(name,args)=>add("tools/call",{name,arguments:args});
    add("initialize",{protocolVersion:"2025-06-18",capabilities:{},clientInfo:{name:"LocalPackageCheck",version:"1"}});
    requests.push({jsonrpc:"2.0",method:"notifications/initialized"});
    add("tools/list");
    add("ping");
    if(compact)for(const tool of advanced)call("bothead_read",{tool});
    call("resource_find",{kind:"compute",force:true});
    call("bothead_dispatch",{execute:true});
    if(!alias) {
        const spec={requestId:"offline-check",project:"lab",operation:"file.sha256",
            file:"sample.txt",title:"test"};
        call("task_submit",{...spec,execute:false});
        call("task_submit",{...spec,execute:true,command:"invalid"});
        call("task_cancel",{id:"test",execute:false});
        call("task_status",{id:"wrong"});
        call("task_status",{requestId:""});
        call("task_status",{requestId:"short"});
        call("task_status",{id:"a".repeat(32),requestId:"lookup-request-01"});
        call("task_submit",{...spec,requestId:"x",execute:true});
        call("task_cancel",{id:"not-a-valid-id",execute:true});
        call("resource_propose",{kind:"compute",requestId:"stale-tool",label:"test"});
        call("resource_receipt",{receipt:"stale"});
        call("task_history",{limit:101});
    }
    if(compact) {
        call("task_status",{id:""});
        call("task_status",{project:"lab",id:"test"});
        call("task_status",{limit:51});
        call("task_status",{detail:true});
        call("task_status",{requestId:"lookup-request-01",limit:2});
        call("task_status",{requestId:"lookup-request-01",project:"lab"});
        call("task_targets",{detail:"true"});
        call("bothead_read",{tool:"task_submit",args:{}});
        call("bothead_read",{tool:"bothead_action",args:{}});
        call("bothead_action",{tool:"resource_propose",args:{kind:"compute"},execute:true});
        call("bothead_read",{tool:"resource_check",args:null});
        call("bothead_read",{tool:"resource_check",args:{action:"forget",id:"drive"}});
        call("bothead_read",{tool:"resource_check",args:{action:"add",id:"drive"}});
        call("bothead_read",{tool:"resource_find",args:{kind:"compute",force:true}});
        call("bothead_read",{tool:"bothead_status",args:{origin:"codex"}});
        call("bothead_read",{tool:"resource_check",args:{action:"list"},execute:true});
        for(const tool of actions)call("bothead_read",{tool,args:{}});
        call("bothead_action",{tool:"bothead_status",execute:true,args:{}});
        call("bothead_action",{tool:"resource_connect",args:{action:"pause",id:"not-a-provider"}});
        call("bothead_action",{tool:"resource_use",args:{action:"open",route:"unknown"},execute:false});
        call("bothead_action",{tool:"resource_connect",execute:true,args:{action:"list"}});
        call("bothead_action",{tool:"resource_connect",execute:true,args:{action:"remember",items:[{id:"drive",cookie:"test"}]}});
        call("bothead_action",{tool:"bothead_dispatch",execute:true,args:{}});
        call("bothead_action",{tool:"bothead_dispatch",execute:true,args:{execute:false}});
        call("bothead_action",{tool:"bothead_dispatch",execute:true,args:{origin:"codex"}});
        call("bothead_action",{tool:"bothead_withdraw",execute:true,args:{id:"test"},extra:true});
        add("tools/list");
    }
    const run=spawnSync(exe,[mode],{windowsHide:true,encoding:"utf8",timeout:45000,
        input:requests.map(r=>JSON.stringify(r)).join("\n")+"\n"});
    if(run.error)throw run.error;
    assert.equal(run.status,0);
    const lines=run.stdout.trim().split(/\r?\n/).map(x=>JSON.parse(x));
    assert.deepEqual(lines.map(x=>x.id),requests.filter(x=>x.id).map(x=>x.id));
    if(alias) {
        // The compatibility resource server rejects non-resource methods at the JSON-RPC layer.
        const rejected=lines.pop();
        assert.equal(requests.at(-1).params.name,"bothead_dispatch");
        assert.equal(rejected.jsonrpc,"2.0");
        assert.equal(rejected.error.code,-32601);
        assert.equal(rejected.result,undefined);
    }
    assert.ok(lines.every(x=>x.jsonrpc==="2.0" && x.result && !x.error));
    const [init,list,ping,...invalid]=lines.map(x=>x.result);
    assert.equal(init.protocolVersion,"2025-06-18");
    assert.equal(init.serverInfo.name,alias?"bothead-resources":"bothead");
    assert.match(init.serverInfo.version,/^\d+\.\d+\.\d+$/);
    assert.deepEqual(ping,{});
    const expected=alias?[...resources]:compact?[...tasks.filter(t=>t!=="task_history"),"bothead_read","bothead_action"]:[...advanced,...tasks];
    assert.deepEqual(list.tools.map(t=>t.name).sort(),expected.sort());
    assert.ok(list.tools.every(t=>t.inputSchema.additionalProperties===false));
    const tool=name=>list.tools.find(t=>t.name===name);
    const read=tool(compact?"bothead_read":"resource_check");
    const write=tool(compact?"bothead_action":"resource_connect");
    const changes=["add","remember","pause","resume","forget","switch_account"];
    assert.equal(read.annotations.readOnlyHint,true);
    assert.equal(write.annotations.readOnlyHint,false);
    if(compact) {
        assert.deepEqual(read.inputSchema.properties.tool.enum.sort(),[...advanced].sort());
        assert.deepEqual(write.inputSchema.properties.tool.enum.sort(),[...actions].sort());
        assert.ok(write.inputSchema.required.includes("execute"));
        assert.equal(write.annotations.destructiveHint,true);
        assert.equal(write.annotations.idempotentHint,false);
        for(const name of advanced) {
            const res=invalid.shift();
            assert.ok(!res.isError);
            const help=JSON.parse(res.content[0].text);
            assert.equal(help.tool,name);
            assert.equal(help.call,actions.includes(name)?"bothead_action":"bothead_read");
            assert.ok(help.fields && !help.fields.execute);
            if(name==="resource_connect")assert.deepEqual(help.action,changes);
            if(name==="resource_check") {
                assert.deepEqual(help.fields.options.via,["cli","mcp","browser"]);
                assert.match(help.fields.options.recipe,/paths/);
            }
        }
        const after=invalid.pop();
        assert.deepEqual(after.tools.map(t=>t.name),list.tools.map(t=>t.name));
    } else {
        assert.equal(read.inputSchema.properties.items.items.additionalProperties,false);
        assert.deepEqual(read.inputSchema.properties.action.enum,["list","inspect","once","template"]);
        assert.deepEqual(write.inputSchema.properties.action.enum,changes);
    }
    for(const r of invalid) {
        assert.equal(r.isError,true);
        assert.match(r.content[0].text,/参数|execute|工具|只读|接入|查询|任务 id/);
    }
    if(!alias) {
        assert.ok(tool("task_submit").inputSchema.required.includes("execute"));
        assert.equal(tool("task_targets").annotations.readOnlyHint,true);
        assert.equal(tool("task_status").annotations.readOnlyHint,true);
        assert.equal(tool("task_status").inputSchema.properties.requestId.type,"string");
        assert.equal(tool("task_submit").inputSchema.properties.command,undefined);
        assert.equal(tool("task_submit").inputSchema.properties.assets.maxItems,511);
        assert.ok(init.instructions.includes("task_submit") && init.instructions.includes("auto"));
    }
    console.log("PASS",mode,init.serverInfo.version,list.tools.length,"tools,",invalid.length,"invalid requests rejected");
}
probe("--mcp");
probe("--mcp-full");
probe("--resource-mcp");
// A bad request must not consume the next message or echo private input.
const invalid=[
    '{"private":"DO-NOT-ECHO"',
    {jsonrpc:"1.0",id:1,method:"tools/call",params:{name:"task_submit"}},
    {jsonrpc:"2.0",id:null,method:"tools/call",params:{name:"task_submit"}},
    {jsonrpc:"2.0",id:{secret:"DO-NOT-ECHO"},method:"ping"},
    {jsonrpc:"2.0",id:2,method:"tools/list",params:[]},
    {jsonrpc:"2.0",id:3,method:"tools/call",params:{name:"task_status",arguments:null}},
    {jsonrpc:"2.0",id:4,method:"tools/call",params:{name:"task_submit",arguments:["DO-NOT-ECHO"]}},
    {jsonrpc:"2.0",method:"tools/call",params:{name:"task_submit"}},
    {jsonrpc:"2.0",id:5,method:"ping"}
];
const run=spawnSync(exe,["--mcp"],{windowsHide:true,encoding:"utf8",timeout:30000,
    input:invalid.map(v=>typeof v==="string"?v:JSON.stringify(v)).join("\n")+"\n"});
assert.equal(run.status,0);
assert.doesNotMatch(run.stdout,/DO-NOT-ECHO/);
const replies=run.stdout.trim().split(/\r?\n/).map(v=>JSON.parse(v));
assert.deepEqual(replies.map(v=>v.id),[null,1,null,null,2,3,4,5]);
assert.deepEqual(replies.slice(0,-1).map(v=>v.error.code),[-32700,-32600,-32600,-32600,-32602,-32602,-32602]);
assert.deepEqual(replies.at(-1).result,{});
console.log("PASS malformed messages, notification isolation and recovery");
