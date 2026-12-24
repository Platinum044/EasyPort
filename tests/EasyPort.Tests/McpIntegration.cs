#if MOCK
using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace EasyPort;

sealed partial class Controller
{
    async Task CheckMcp()
    {
        settings.Show(null);
        settings.Groups.SelectedItem=settings.Groups.Items[2];
        Check(settings.Access.SelectedIndex==0 && pipe==null,"MCP defaults off");
        settings.Access.SelectedIndex=1;
        Check(pipe!=null && prefs.McpAccess==McpAccess.ReadOnly,"MCP read-only service started");
        await Task.Delay(250);
        var display=JsonSerializer.Deserialize<JsonElement>(settings.ClientConfig.Text)
            .GetProperty("mcpServers").GetProperty("easyport");
        var command=display.GetProperty("command").GetString();
        var argument=display.GetProperty("args").EnumerateArray().Single().GetString();
        Check(command==Environment.ProcessPath && argument=="--mcp" && settings.ClientConfig.ActualHeight>100,
            "visible multi-line MCP JSON contains the executable and stdio argument");
        settings.search.Text="MCP";
        await Task.Delay(250);
        await Snap(main,"mcp-config");
        settings.search.Text="";
        int before=Monitor.Writes;
        var outside=screens.Single(p=>p.Device.Number==2);
        var utf8=new UTF8Encoding(false);
        using var client=Process.Start(new ProcessStartInfo(command,argument) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=utf8,StandardOutputEncoding=utf8
        });
        var input=client.StandardInput;
        input.NewLine="\n";
        input.AutoFlush=true;
        int sequence=0;
        async Task<JsonElement> Rpc(string method,object parameters)
        {
            int id=++sequence;
            await input.WriteLineAsync(JsonSerializer.Serialize(new {jsonrpc="2.0",id,method,@params=parameters}));
            var line=await client.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var response=JsonSerializer.Deserialize<JsonElement>(line);
            if(response.GetProperty("id").GetInt32()!=id) throw new Exception("MCP response ID mismatch");
            return response;
        }
        async Task<JsonElement> Call(string name,object arguments) =>
            (await Rpc("tools/call",new {name,arguments})).GetProperty("result");
        async Task<int> Tools() =>
            (await Rpc("tools/list",new {})).GetProperty("result").GetProperty("tools").GetArrayLength();

        try
        {
            var hello=await Rpc("initialize",new {protocolVersion="2025-11-25",capabilities=new {},
                clientInfo=new {name="EasyPort-UI-test",version="1.0"}});
            Check(hello.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString()=="EasyPort",
                "MCP child stdio handshake");
            await input.WriteLineAsync(JsonSerializer.Serialize(new {jsonrpc="2.0",method="notifications/initialized"}));
            Check(await Tools()==2,"MCP exposes only two read tools");
            var list=await Call("list_monitors",new {});
            var text=list.GetProperty("content")[0].GetProperty("text").GetString();
            var rows=JsonSerializer.Deserialize<JsonElement>(text).GetProperty("monitors");
            Check(rows.GetArrayLength()==2 && !text.Contains(outside.Device.Id) &&
                rows.EnumerateArray().Single(m=>m.GetProperty("monitor").GetInt32()==2).GetProperty("port").GetUInt32()==6,
                "MCP monitor snapshot and filtered device identity");
            var change=new {monitor=2,setting="brightness",percent=54};
            Check((await Call("set_level",change)).GetProperty("isError").GetBoolean() && Monitor.Writes==before,
                "MCP read-only blocks direct writes");
            settings.Access.SelectedIndex=2;
            Check(await Tools()==5,"MCP active client picks up control permission");
            var invalid=await Rpc("tools/call",new {name="switch_input",arguments=new {monitor=2,port=17}});
            Check(invalid.GetProperty("error").GetProperty("code").GetInt32()==-32602 && Monitor.Writes==before,
                "MCP rejects undeclared switch target");
            var written=await Call("set_level",change);
            Check(!written.GetProperty("isError").GetBoolean() && Monitor.Writes==before+1 &&
                outside.Get(0x10).Current==54 && popup.Sliders[(outside.Device.Id,0x10)].Value==54,
                "MCP mock brightness applied and shown");
            settings.Confirmation.IsOn=true;
            testDialog=null;
            var request=Call("switch_input",new {monitor=2,port=5});
            for(int i=0;i<100 && !(asking && testDialog?.IsLoaded==true) && !request.IsCompleted;i++)
                await Task.Delay(50);
            Check(asking && testDialog!=null && !request.IsCompleted && Monitor.Writes==before+1,
                "MCP switch waits for GUI confirmation");
            testDialog.Hide();
            var cancelled=await request;
            Check(cancelled.GetProperty("isError").GetBoolean() && !asking && Monitor.Writes==before+1 &&
                outside.Get(0x60).Current==6,"MCP cancellation leaves HDMI 2 active");
            settings.Access.SelectedIndex=0;
            var disabled=await Rpc("tools/list",new {});
            Check(pipe==null && disabled.TryGetProperty("error",out _) && Preferences.Open().McpAccess==McpAccess.Off,
                "MCP disabled for an existing stdio session");
        }
        finally
        {
            input.Close();
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        Check(client.ExitCode==0,"MCP stdio exits on EOF");
    }
}
#endif
