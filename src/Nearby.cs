using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;
using System.Diagnostics;

internal sealed class LanPeer {
    internal string Name,Pin;
    internal bool MouseOnly { get { return Name!=null && Name.EndsWith("-Mouse",StringComparison.Ordinal); } }
    internal IPAddress Address;
    internal int Port;
    internal long Seen;
    internal string Label{get{return Name+"   ·   "+Address;}}
    internal static LanPeer Decode(byte[] data,IPAddress address){
        if(data==null || data.Length>200)return null;
        string[] fields=Encoding.ASCII.GetString(data).Split('|');
        int port;
        if(fields.Length!=4 || fields[0]!="servertry/1" || fields[1].Length!=64 ||
           !fields[1].All(c=>Uri.IsHexDigit(c)) || !int.TryParse(fields[2],out port) || port<1024 || port>65535 ||
           fields[3].Length<1 || fields[3].Length>63 || !fields[3].All(c=>Char.IsLetterOrDigit(c)||c=='-'||c=='_'||c=='?'))return null;
        return new LanPeer{Name=fields[3],Pin=fields[1],Address=address,Port=port,Seen=Stopwatch.GetTimestamp()};
    }
    internal bool Fresh{get{return Stopwatch.GetTimestamp()-Seen<9L*Stopwatch.Frequency;}}
}
internal static class LanTls {
    internal static X509Certificate2 NewIdentity(){
        using(var rsa=new RSACng(2048)){
            var request=new CertificateRequest("CN=servertry",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            using(var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(1))){
                // Schannel on Framework needs a temporary key container. No store or trust changes.
                byte[] pfx=cert.Export(X509ContentType.Pfx);
                try{return new X509Certificate2(pfx);}finally{Array.Clear(pfx,0,pfx.Length);}
            }
        }
    }
    internal static string Pin(X509Certificate cert){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(cert.GetRawCertData())).Replace("-","");
    }
    internal static SslStream Authenticate(TcpClient socket,X509Certificate2 identity,string expected,bool initiator){
        socket.NoDelay=true;
        socket.ReceiveTimeout=socket.SendTimeout=6000;
        var stream=new SslStream(socket.GetStream(),false,(o,cert,chain,err)=>cert!=null && Pin(cert)==expected);
        try{
            if(initiator)stream.AuthenticateAsClient("servertry",new X509CertificateCollection{identity},SslProtocols.Tls12,false);
            else stream.AuthenticateAsServer(identity,true,SslProtocols.Tls12,false);
            if(!stream.IsMutuallyAuthenticated || !stream.IsEncrypted || !stream.IsSigned || Pin(stream.RemoteCertificate)!=expected)
                throw new AuthenticationException();
            return stream;
        }catch{stream.Dispose();throw;}
    }
}
internal sealed class LanLink : IDisposable {
    internal readonly LanPeer Peer;
    internal readonly bool Sender;
    readonly TcpClient socket;
    readonly BlockingCollection<int[]> queue=new BlockingCollection<int[]>(384);
    readonly ManualResetEventSlim consent=new ManualResetEventSlim();
    int closed;
    internal volatile bool Approved;
    internal bool Closed{get{return Volatile.Read(ref closed)!=0;}}
    internal LanLink(TcpClient client,LanPeer peer,bool sender){socket=client;Peer=peer;Sender=sender;}
    internal void Allow(){consent.Set();}
    internal void Start(X509Certificate2 identity,Action<LanLink,string> status,Action<LanLink,int,int,int> input){
        ThreadPool.QueueUserWorkItem(delegate{
            string end="连接已断开";
            try{
                if(Sender){
                    var result=socket.BeginConnect(Peer.Address,Peer.Port,null,null);
                    if(!result.AsyncWaitHandle.WaitOne(5500))throw new IOException();
                    socket.EndConnect(result);
                }
                using(var stream=LanTls.Authenticate(socket,identity,Peer.Pin,Sender)){
                    if(Closed)return;
                    string left=LanTls.Pin(identity).Substring(0,8),right=Peer.Pin.Substring(0,8);
                    status(this,"verify:"+(Sender?left+" · "+right:right+" · "+left));
                    if(Sender){
                        socket.ReceiveTimeout=36000;
                        if(stream.ReadByte()!=1)throw new IOException();
                    }else{
                        if(!consent.Wait(30000) || Closed){end="未允许本次请求";return;}
                        stream.WriteByte(1);
                    }
                    socket.ReceiveTimeout=8000;
                    Approved=true;status(this,"ready");
                    ThreadPool.QueueUserWorkItem(delegate{
                        try{
                            var writer=new BinaryWriter(stream);
                            while(!Closed){
                                int[] frame;
                                if(!queue.TryTake(out frame,1600))frame=new[]{0,0,0};
                                byte[] b=new byte[9];b[0]=(byte)frame[0];
                                Buffer.BlockCopy(frame,4,b,1,8);writer.Write(b);
                            }
                        }catch{Dispose();}
                    });
                    var reader=new BinaryReader(stream);
                    while(!Closed){
                        int type=reader.ReadByte(),a=reader.ReadInt32(),b=reader.ReadInt32();
                        if(type==0)continue;
                        if(!Valid(Sender,type,a,b))throw new IOException();
                        if(!Closed)input(this,type,a,b);
                    }
                }
            }catch(Exception){if(!Approved)end="连接未完成，请确认两端正在发现并允许本次连接。";}
            finally{Dispose();status(this,end);}
        });
    }
    internal static bool Valid(bool sender,int kind,int a,int b){
        if(sender)return kind==7 && a==0 && b==0;
        switch(kind){
            case 1:return a>=0 && a<4 && b>=0 && b<=65535;
            case 2:return a>=-4096 && a<=4096 && b>=-4096 && b<=4096;
            case 3:return a>=0 && a<=2 && (b==0 || b==1);
            case 4:return a>=-2400 && a<=2400 && b==0;
            case 5:return a>=8 && a<=254 && a!=27 && a!=123 && a!=91 && a!=92 && (b==0 || b==1);
            case 6:return a==0 && b==0;
            default:return false;
        }
    }
    internal void Send(int t,int a=0,int b=0){
        if(!Closed && Approved && Valid(!Sender,t,a,b) && !queue.TryAdd(new[]{t,a,b}))Dispose();
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref closed,1)!=0)return;
        Approved=false;consent.Set();try{socket.Close();}catch{}
    }
}
internal sealed class Nearby : IDisposable {
    const int Port=41731;
    readonly object gate=new object();
    readonly Dictionary<string,LanPeer> peers=new Dictionary<string,LanPeer>();
    internal Action<LanLink,string> Status;
    internal Action<LanLink,int,int,int> Input;
    internal Action<string> Info;
    internal volatile LanLink Link;
    internal volatile bool Closed;
    X509Certificate2 identity;
    UdpClient udp;TcpListener tcp;
    IPAddress local,mask;
    internal LanPeer[] Peers(){lock(gate)return peers.Values.Where(p=>p.Fresh).OrderBy(p=>p.Name).ToArray();}
    internal static bool Private(IPAddress ip){
        byte[] a=ip.GetAddressBytes();
        return a.Length==4 && (a[0]==10 || a[0]==192 && a[1]==168 || a[0]==172 && a[1]>=16 && a[1]<=31);
    }
    internal static bool SameLan(IPAddress ip,IPAddress local,IPAddress mask){
        if(!Private(ip) || ip.Equals(local))return false;
        byte[] a=ip.GetAddressBytes(),b=local.GetAddressBytes(),m=mask.GetAddressBytes();
        return Enumerable.Range(0,4).All(i=>(a[i]&m[i])==(b[i]&m[i]));
    }
    internal void Start(){
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                var candidates=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
                    (n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType==NetworkInterfaceType.Ethernet))
                    .OrderByDescending(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)
                    .ThenByDescending(n=>n.GetIPProperties().GatewayAddresses.Count>0);
                var addr=candidates.SelectMany(n=>n.GetIPProperties().UnicastAddresses).FirstOrDefault(u=>Private(u.Address) && u.IPv4Mask!=null);
                if(addr==null){Info("未找到可用的局域网地址，请检查 Wi-Fi 或以太网。");return;}
                local=addr.Address;mask=addr.IPv4Mask;
                byte[] dest=local.GetAddressBytes(),m=mask.GetAddressBytes();
                for(int i=0;i<4;i++)dest[i]=(byte)(dest[i]|(~m[i]&255));
                var target=new IPEndPoint(new IPAddress(dest),Port);
                using(var cert=LanTls.NewIdentity()){
                    identity=cert;
                    lock(gate){
                        if(Closed)return;
                        tcp=new TcpListener(local,Port);tcp.Start(3);
                        udp=new UdpClient(Port);udp.EnableBroadcast=true;udp.Client.ReceiveTimeout=400;
                    }
                    string pin=LanTls.Pin(cert);
                    var packet=Encoding.ASCII.GetBytes("servertry/1|"+pin+"|"+Port+"|"+Environment.MachineName.Replace(' ','_'));
                    Info("正在发现   ·   "+local+"   ·   请在另一台电脑打开「键鼠共享」。");
                    var timer=Stopwatch.StartNew();long next=0;
                    while(!Closed){
                        if(timer.ElapsedMilliseconds>=next){
                            next=timer.ElapsedMilliseconds+2000;
                            if(Link==null)udp.Send(packet,packet.Length,target);
                            lock(gate)foreach(var k in peers.Where(x=>!x.Value.Fresh).Select(x=>x.Key).ToArray())peers.Remove(k);
                        }
                        if(tcp.Pending()){
                            var c=tcp.AcceptTcpClient();
                            var from=((IPEndPoint)c.Client.RemoteEndPoint).Address;
                            var peer=Peers().FirstOrDefault(p=>p.Address.Equals(from));
                            if(peer==null || !Begin(peer,c,false))c.Close();
                        }
                        try{
                            IPEndPoint from=null;var data=udp.Receive(ref from);
                            if(!SameLan(from.Address,local,mask) || from.Port!=Port)continue;
                            var p=LanPeer.Decode(data,from.Address);
                            if(p==null || p.Pin==pin || p.Port!=Port)continue;
                            lock(gate)if(peers.Count<64 || peers.ContainsKey(from.Address.ToString()))peers[from.Address.ToString()]=p;
                        }catch(SocketException ex){if(ex.SocketErrorCode!=SocketError.TimedOut && ex.SocketErrorCode!=SocketError.ConnectionReset)throw;}
                    }
                }
            }catch(Exception){if(!Closed)Info("局域网发现不可用，请检查网络、端口占用和防火墙。");}
            finally{Dispose();}
        });
    }
    internal void Connect(LanPeer peer){
        var client=new TcpClient();
        if(!Begin(peer,client,true))client.Close();
    }
    bool Begin(LanPeer peer,TcpClient client,bool sender){
        lock(gate){
            if(Closed || Link!=null || !peer.Fresh || !SameLan(peer.Address,local,mask))return false;
            Link=new LanLink(client,peer,sender);
            Link.Start(identity,delegate(LanLink link,string message){
                if(link.Closed)lock(gate)if(Link==link)Link=null;
                if(!Closed)Status(link,message);
            },Input);
            return true;
        }
    }
    public void Dispose(){
        lock(gate){
            if(Closed)return;Closed=true;
            if(Link!=null)Link.Dispose();
            if(udp!=null)udp.Close();if(tcp!=null)tcp.Stop();
        }
    }
}
