using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
namespace Studio;

// No audio on disk, network service, command execution, or queue of stale requests.
// If the local models cannot start, the ordinary decoder remains active.
sealed class NeuralReader : IDisposable {
    internal sealed record Result(string words,double score,bool error=false);
    readonly object gate=new();
    Process worker;
    bool closed,failed;
    int occupied;
    static readonly string folder=Path.Combine(AppContext.BaseDirectory,"Neural");
    public static bool Installed=>File.Exists(Path.Combine(folder,"python.exe"))&&File.Exists(Path.Combine(folder,"recognize.py"));
    public bool Failed=>failed;
    Process Launch(){
        lock(gate){
            if(closed||failed)return null;
            if(worker!=null)return worker;
            var start=new ProcessStartInfo(Path.Combine(folder,"python.exe")){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
                RedirectStandardInput=true,StandardInputEncoding=new UTF8Encoding(false),
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
            };
            start.ArgumentList.Add("-I");start.ArgumentList.Add("-B");start.ArgumentList.Add(Path.Combine(folder,"recognize.py"));
            worker=Process.Start(start)??throw new IOException("Модели не загрузились.");
            worker.BeginErrorReadLine();
            try{worker.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
            return worker;
        }
    }
    bool loaded;
    public async Task<Result> Verify(byte[] pcm,string expected){
        if(closed||failed||Interlocked.CompareExchange(ref occupied,1,0)!=0)return null;
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(loaded?8:45));
            var p=await Task.Run(Launch).ConfigureAwait(false);
            if(p==null)return null;
            if(!loaded){
                if(await p.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false)!="READY")throw new IOException();
                loaded=true;
            }
            if(pcm==null||pcm.Length is <9600 or >Voice.NeuralPcmLimit)return null;
            string json=JsonSerializer.Serialize(new {pcm,expected});
            await p.StandardInput.WriteLineAsync(json.AsMemory(),timeout.Token).ConfigureAwait(false);
            await p.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
            var data=await p.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            if(data==null||data.Length>10000)throw new IOException();
            var result=JsonSerializer.Deserialize<Result>(data);
            if(result?.error==true)throw new IOException();
            return result;
        }catch(Exception){
            failed=true;Dispose();return null;
        }finally{Volatile.Write(ref occupied,0);}
    }
    public void Dispose(){
        Process p;
        lock(gate){closed=true;p=worker;worker=null;}
        if(p==null)return;
        try{if(!p.HasExited)p.Kill();}catch{}
        p.Dispose();
    }
}
