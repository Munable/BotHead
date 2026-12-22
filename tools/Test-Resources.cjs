// Uses only built-in Node modules. No project, account, peer, file or balance is printed.
"use strict";
const assert = require("node:assert/strict");
const path = require("node:path");
const { spawnSync } = require("node:child_process");
const exe = path.resolve(process.argv[2] || path.join(__dirname,"..","dist","BotHead.exe"));
function probe(mode) {
    const requests = [];
    const add = (method,params={}) => requests.push({ jsonrpc:"2.0",id:requests.length+1,method,params });
    add("initialize", { protocolVersion:"2025-06-18",capabilities:{},clientInfo:{name:"BotHeadLocalCheck",version:"1"} });
    requests.push({jsonrpc:"2.0",method:"notifications/initialized"});
    add("tools/list");
    add("ping");
    if (mode==="--resource-mcp") {
        add("tools/call",{name:"resource_find",arguments:{kind:"other",allowOnline:false}});
        add("tools/call",{name:"resource_find",arguments:{kind:"other",force:true}});
        add("tools/call",{name:"resource_find",arguments:{kind:"video",label:"Flow",allowOnline:false}});
        add("tools/call",{name:"resource_find",arguments:{kind:"video",label:"Flow",allowOnline:true}});
    }
    const run = spawnSync(exe,[mode],{windowsHide:true,encoding:"utf8",timeout:30000,
        input:requests.map(r=>JSON.stringify(r)).join("\n")+"\n"});
    if (run.error) throw run.error;
    assert.equal(run.status,0);
    const lines=run.stdout.trim().split(/\r?\n/).map(x=>JSON.parse(x));
    assert.deepEqual(lines.map(x=>x.id),requests.filter(x=>x.id).map(x=>x.id));
    assert.ok(lines.every(x=>x.jsonrpc==="2.0" && x.result && !x.error));
    const [init,list,ping,find,invalid,offline,online]=lines.map(x=>x.result);
    assert.equal(init.protocolVersion,"2025-06-18");
    assert.deepEqual(ping,{});
    const names=list.tools.map(t=>t.name).sort();
    if (mode==="--resource-mcp") {
        assert.equal(init.serverInfo.name,"bothead-resources");
        assert.deepEqual(names,["resource_find","resource_prepare","resource_propose","resource_receipt","resource_use","studio_media","studio_read","studio_update"]);
        assert.ok(list.tools.every(t=>t.inputSchema.additionalProperties===false));
        const match=JSON.parse(find.content[0].text);
        assert.equal(typeof match.available,"boolean");
        assert.ok(!match.available || (match.local && match.requiresReview));
        assert.equal(invalid.isError,true);
        assert.match(invalid.content[0].text,/参数/);
        const actions=list.tools.find(t=>t.name==="resource_use").inputSchema.properties.action.enum;
        assert.ok(actions.includes("open") && !actions.includes("draft"));
        assert.ok(!offline.isError && !online.isError);
        const localOnly=JSON.parse(offline.content[0].text);
        assert.ok(!localOnly.site && !localOnly.route);
        const web=JSON.parse(online.content[0].text);
        if (web.eligible) {
            assert.equal(web.browser,"default");
            assert.equal(web.site,"https://flow.google.com/");
            assert.ok(web.browserUse && web.requiresReview && !web.peers && !("canDraft" in web));
            console.log("PASS registered browser route. No browser launched.");
        } else {
            assert.ok(!web.site && !web.route);
            console.log("PASS unavailable browser route stays private.");
        }
    } else {
        assert.equal(init.serverInfo.name,"bothead");
        assert.deepEqual(names,["dispatch","followup","history","job","result","status","withdraw"].map(x=>"bothead_"+x));
    }
    console.log("PASS",init.serverInfo.name,init.serverInfo.version,names.length,"tools");
    return init.serverInfo.version;
}
assert.equal(probe("--resource-mcp"),probe("--mcp"));
console.log("PASS independent native entry points. No model prompt or job submitted.");
