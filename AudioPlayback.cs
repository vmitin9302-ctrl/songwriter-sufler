using NAudio.CoreAudioApi;
using System.Threading;
namespace Studio;

// Read only the instantaneous level on active Windows outputs. No render
// samples, session names or loopback recordings ever enter the app.
internal sealed class AudioPlayback : IDisposable {
    internal sealed class Gate {
        long lastPeak=-1000;
        public bool Blocked {get;private set;}
        public bool Sample(long ms,float peak){
            // An isolated system click should not interrupt the current take.
            if(peak>=.0015f){
                if(ms-lastPeak<=65)Blocked=true;
                lastPeak=ms;
            }
            // Keep the mic closed while the last sound decays in the room.
            if(ms-lastPeak>=360)Blocked=false;
            return Blocked;
        }
    }
    readonly CancellationTokenSource cancel=new();
    readonly Action<bool> changed;
    readonly Action<string> error;
    public AudioPlayback(Action<bool> changed,Action<string> error){
        this.changed=changed;this.error=error;
        var thread=new Thread(Observe){IsBackground=true,Name="Audio output levels"};
        thread.Start();
    }
    void Observe(){
        var token=cancel.Token;
        var devices=new List<MMDevice>();
        void Release(){
            foreach(var device in devices)try{device.Dispose();}catch{}
            devices.Clear();
        }
        try{
            using var endpoints=new MMDeviceEnumerator();
            var gate=new Gate();
            long refresh=0;
            bool previous=false;
            int attempts=0;
            while(!token.IsCancellationRequested){
                long now=Environment.TickCount64;
                float peak=0;
                try{
                    if(now>=refresh){
                        Release();
                        foreach(var device in endpoints.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))
                            devices.Add(device);
                        refresh=now+2000;
                    }
                    foreach(var device in devices)
                        peak=Math.Max(peak,device.AudioMeterInformation.MasterPeakValue);
                    attempts=0;
                }catch when(++attempts<=3){
                    // HDMI and Bluetooth endpoints can disappear mid-poll.
                    refresh=0;
                    if(!previous){changed(true);previous=true;}
                    token.WaitHandle.WaitOne(100);
                    continue;
                }
                bool state=gate.Sample(now,peak);
                if(previous!=state){changed(state);previous=state;}
                token.WaitHandle.WaitOne(20);
            }
        }catch(Exception){
            if(!token.IsCancellationRequested)
                error("Не читается уровень звука Windows. Проверь устройство вывода или отключи защиту при работе в наушниках.");
        }finally{Release();cancel.Dispose();}
    }
    public void Dispose(){try{cancel.Cancel();}catch(ObjectDisposedException){}}
}
