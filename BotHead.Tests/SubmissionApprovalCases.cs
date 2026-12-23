using System.IO;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // This mode creates its own temporary Codex home before opening any RPC.
    // It never accepts a config path and never runs an MCP server or model.
    static async Task SubmissionApprovalCases()
    {
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"BotHead-approval-"+Id())).FullName;
        var saved=Environment.GetEnvironmentVariable("CODEX_HOME");
        Environment.SetEnvironmentVariable("CODEX_HOME",dir);
        try
        {
            string exe=Path.Combine(dir,"BotHead.exe");
            string path=Path.Combine(dir,"config.toml");
            const string unrelated="[mcp_servers.bothead.tools.task_cancel]\napproval_mode = \"prompt\"";
            var text="# local approval test\n[mcp_servers.bothead]\ncommand = '"+exe+"'\nargs = [\"--mcp\"]\n"+unrelated+"\n";
            File.WriteAllText(path,text);
            async Task<bool?> Change(Func<bool,bool> decide)
            {
                using var rpc=new CodexRpc(dir);
                return await SubmissionApproval.Change(rpc,exe,decide);
            }
            async Task<bool> Refused(Func<bool,bool> decide)
            {
                try { await Change(decide);return false; }
                catch(Exception e) when(e is InvalidOperationException or IOException){return true;}
            }
            Check(await Change(_=>false)==null && File.ReadAllText(path)==text,"dismissal leaves the profile unchanged");
            Check(await Change(allow=>allow)==true && File.ReadAllText(path).Contains(unrelated) &&
                File.ReadAllText(path).Contains("[mcp_servers.bothead.tools.task_submit]") &&
                !File.ReadAllText(path).Contains("bothead_action"),"only program submission is opted in");
            Check(await Change(allow=>!allow)==false && !File.ReadAllText(path).Contains("\"approve\"") &&
                File.ReadAllText(path).Contains(unrelated),"restore removes the single preference");
            File.WriteAllText(path,text);
            // Codex versions the parsed settings. Exercise a semantic edit
            // rather than a comment that the native writer can preserve.
            var edit=text.Replace("--mcp","--mcp-full");
            Check(await Refused(_=>{File.WriteAllText(path,edit);return true;}) &&
                File.ReadAllText(path)==edit,"registration changed before confirmation, refusing to write");
            File.WriteAllText(path,text);
            var competing=text+"\n[mcp_servers.bothead.tools.task_submit]\napproval_mode=\"prompt\"\n";
            Check(await Refused(_=>{File.WriteAllText(path,competing);return true;}) &&
                File.ReadAllText(path)==competing,"a competing task preference cannot be overwritten");
            int asks=0;
            foreach(var other in new[]{text.Replace(exe,exe+".old"),text.Replace("--mcp","--mcp-full"),
                text.Replace("command =","enabled=false\ncommand ="),
                text+"\n[mcp_servers.bothead.tools.task_submit]\napproval_mode=\"prompt\"\n"})
            {
                File.WriteAllText(path,other);
                Check(await Refused(_=>{asks++;return true;}) && asks==0 && File.ReadAllText(path)==other,
                    "wrong, disabled or separately managed servers retain their settings");
            }
        }
        finally{Environment.SetEnvironmentVariable("CODEX_HOME",saved);}
    }
}
