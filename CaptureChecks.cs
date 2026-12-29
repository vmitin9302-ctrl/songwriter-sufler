#if BROWSER_CHECK
using System.IO;

namespace Studio;
// Only the CI build injects PCM. No microphone is opened by this test.
sealed partial class Voice {
    internal static async Task CheckRestarts(string path,int cycles,CancellationToken token){
        byte[][] packets=File.ReadAllBytes(path).Chunk(PacketBytes).ToArray();
        if(packets.Length<30)throw new InvalidDataException("Missing synthetic voice");
        var words=MatchRu.Words("Друзья, всем привет!");
        for(int i=0;i<cycles;i++){
            token.ThrowIfCancellationRequested();
            using var prior=new Voice(-1,i%2==0){ProtectPlayback=false};
            using var source=new Capture(prior,true);
            prior.source=source;
            using var transfer=prior.Hold();
            using var current=new Voice(-1,i%2==0){ProtectPlayback=false};
            var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var heard=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int callbacks=0;
            string failure=null;
            current.LiveReady+=_=>ready.TrySetResult();
            current.Heard+=(text,final)=>{
                Interlocked.Increment(ref callbacks);
                if(final&&MatchRu.Align(words,0,text)==words.Length)heard.TrySetResult();
            };
            current.Failed+=message=>{failure=message;heard.TrySetException(new IOException(message));};
            await current.Start(words,carry:transfer).ConfigureAwait(false);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(8),token).ConfigureAwait(false);
            if(current.source!=source)throw new IOException("Unexpected capture");
            foreach(var block in packets){
                while(current.q.Count>=12)await Task.Delay(1,token).ConfigureAwait(false);
                source.Input(block);
                if(heard.Task.IsCompleted)break;
            }
            await heard.Task.WaitAsync(TimeSpan.FromSeconds(8),token).ConfigureAwait(false);
            current.Dispose();
            current.Dispose();
            await current.worker.WaitAsync(TimeSpan.FromSeconds(8),token).ConfigureAwait(false);
            var before=callbacks;
            source.Input(packets[0]);
            source.Error("late callback");
            if(failure!=null||before==0||callbacks!=before||current.LiveEpoch(0)||!current.q.IsCompleted||source.Attach(prior))
                throw new IOException("Voice capture did not stop cleanly");
        }
    }
}
#endif
