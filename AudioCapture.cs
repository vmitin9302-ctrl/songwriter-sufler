using System.IO;
using NAudio.Wave;
using System.Threading;
namespace Studio;

sealed partial class Voice {
    // One owner at a time. The capture, playback guard and WinMM buffers stay
    // attached during a Chrome transition. A lease has to be consumed once
    // or disposed; it never references the previous window or decoder.
    sealed class Carry(Capture source):IDisposable {
        Capture capture=source;
        public Capture Take()=>Interlocked.Exchange(ref capture,null);
        public void Dispose()=>Take()?.Close();
    }
    sealed class Capture : IDisposable {
        const int Limit=Rate*2*8;
        readonly object sync=new();
        readonly Queue<byte[]> retained=new();
        readonly WaveInEvent mic;
        readonly int index;
        readonly bool protect;
        Voice owner;
        bool closed,playing;
        int bytes;
        AudioPlayback playback;
        string failure;
        public Capture(Voice voice,bool simulated=false){
            owner=voice;index=voice.index;protect=voice.ProtectPlayback;
            if(simulated)return;
            mic=new WaveInEvent {DeviceNumber=index,WaveFormat=new WaveFormat(Rate,16,1),
                BufferMilliseconds=PacketMs,NumberOfBuffers=6};
            mic.DataAvailable+=(s,e)=>{
                if(e.BytesRecorded!=0)Input(e.Buffer.AsSpan(0,e.BytesRecorded));
            };
            mic.RecordingStopped+=(s,e)=>Error("Микрофон отключён. "+e.Exception?.Message);
        }
        public void Start(){
            if(protect&&OperatingSystem.IsWindows())playback=new AudioPlayback(Playback,Error);
            mic.StartRecording();
        }
        void Clear(){
            while(retained.TryDequeue(out var packet))Array.Clear(packet);
            bytes=0;
        }
        void Keep(byte[] packet){
            if(packet.Length==0||packet.Length>Limit)return;
            while(bytes+packet.Length>Limit){
                var old=retained.Dequeue();
                bytes-=old.Length;
                Array.Clear(old);
            }
            retained.Enqueue(packet);bytes+=packet.Length;
        }
        public void Input(ReadOnlySpan<byte> pcm){
            Voice overflow;
            lock(sync){
                if(closed||failure!=null)return;
                if(playing){
                    // Preserve the input heartbeat even with a long video.
                    // Never retain or decode speaker-contaminated samples.
                    if(owner!=null&&!owner.Inactive&&owner.q.Count==0)
                        owner.q.TryAdd(Array.Empty<byte>());
                    return;
                }
                // NAudio reuses its own buffers as soon as this callback returns.
                if(owner==null){Keep(pcm.ToArray());return;}
                if(owner.Inactive||owner.q.TryAdd(pcm.ToArray()))return;
                overflow=owner;
            }
            overflow.Fail("Не успеваю обработать звук. Закрой лишние программы.");
        }
        public void Error(string message){
            Voice current;
            lock(sync){
                if(closed||failure!=null)return;
                failure=message;Clear();current=owner;
            }
            current?.Fail(message);
        }
        public void Playback(bool blocked){
            Voice current;
            lock(sync){
                if(closed||playing==blocked||failure!=null)return;
                playing=blocked;
                if(blocked)Clear();
                current=owner;
                if(current==null||current.Inactive)return;
                if(blocked){
                    Interlocked.Increment(ref current.epoch);
                    while(current.q.TryTake(out _)){}
                    current.q.TryAdd(Array.Empty<byte>()); // Wake the worker to discard both decoders.
                }
                Volatile.Write(ref current.muted,blocked?1:0);
            }
            current.Playback?.Invoke(blocked);
        }
        public Carry Detach(Voice from){
            lock(sync){
                if(closed||owner!=from||from.Inactive||failure!=null)return null;
                owner=null;
                Interlocked.Exchange(ref from.stopped,1);
                from.q.CompleteAdding();
                while(from.q.TryTake(out var pending))Keep(pending);
                return new Carry(this);
            }
        }
        public bool Attach(Voice next){
            lock(sync){
                if(closed||owner!=null||next.index!=index||next.ProtectPlayback!=protect)return false;
                if(failure!=null)throw new IOException(failure);
                owner=next;
                next.muted=playing?1:0;
                next.catchup=retained.ToArray();
                retained.Clear();bytes=0;
                return true;
            }
        }
        public void Dispose()=>Close();
        public void Close(Voice expected=null){
            lock(sync){
                if(closed||expected!=null&&owner!=expected)return;
                closed=true;owner=null;Clear();
            }
            playback?.Dispose();
            try{mic?.StopRecording();}catch{}
            try{mic?.Dispose();}catch{}
        }
    }
    public IDisposable Hold()=>source?.Detach(this);

    static void CheckCapture(Action<bool,string> check){
        // No sound hardware or system APIs. Exercise the actual routing and
        // buffer transfer used by the WinMM callback.
        var gate=new AudioPlayback.Gate();
        check(!gate.Sample(0,.9f)&&!gate.Sample(100,0),"isolated output spike ignored");
        check(!gate.Sample(250,.2f)&&gate.Sample(270,.1f)&&gate.Sample(600,0)
            &&!gate.Sample(650,0),"output guard holds through echo");
        using var old=new Voice(-1,true);
        var capture=new Capture(old,true);
        old.source=capture;
        var block=new byte[PacketBytes];
        capture.Input(block);
        using var lease=old.Hold() as Carry;
        old.Dispose();
        for(int i=0;i<208;i++){
            block[0]=(byte)i;
            capture.Input(block);
        }
        using var next=new Voice(-1,true);
        next.source=lease.Take();
        check(next.source.Attach(next)&&next.catchup.Length==200&&next.catchup.First()[0]==8
            &&next.catchup.Last()[0]==207,"one continuous capture retains last eight seconds");
        lease.Dispose();
        check(lease.Take()==null&&old.Hold()==null,"handoff is single use");
        capture.Input(block);
        check(next.q.TryTake(out var received)&&received[0]==207,"live audio after transfer");
        var states=new List<bool>();
        next.Playback+=states.Add;
        capture.Input(block);
        int generation=next.epoch;
        check(next.LiveEpoch(generation),"live decoder ready for current epoch");
        next.acceptedEpoch=next.epoch;
        check(next.CanDeliverButton,"button delivery current epoch");
        capture.Playback(true);
        capture.Input(block);
        capture.Playback(false);
        check(!next.LiveEpoch(generation)&&!next.CanDeliverButton,"discard pending command after playback");
        check(next.q.Count==1&&next.q.TryTake(out var signal)&&signal.Length==0&&next.epoch==1
            &&states.SequenceEqual([true,false]),"discard output and interrupt the old recognition epoch");
        using var cancel=next.Hold() as Carry;
        capture.Input(block);
        cancel.Dispose();
        check(cancel.Take()==null,"cancelled transition cannot replay");
        var segment=new Segment();
        segment.Push(new byte[PacketBytes]);
        check(segment.Finish()==null,"do not send silence to the local second pass");
        Array.Fill(block,(byte)10);
        segment.Push(block);
        check(segment.Finish().SequenceEqual(block)&&segment.Finish()==null,"one PCM result per speech endpoint");
    }
}
