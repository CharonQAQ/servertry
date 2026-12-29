using System;
using System.Net;
using System.Net.Sockets;
using System.IO;

// Exercise the shipping Windows TLS implementation without touching desktop input.
class Interop {
    static int Main(string[] args) {
        bool sender=args[0]=="send";
        using(var id=LanTls.NewIdentity()){
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            Console.WriteLine(LanTls.Pin(id)+" "+((IPEndPoint)server.LocalEndpoint).Port);
            string[] parts=Console.ReadLine().Split(' ');
            using(var socket=sender?new TcpClient("127.0.0.1",Int32.Parse(parts[1])):server.AcceptTcpClient())
            using(var tls=LanTls.Authenticate(socket,id,parts[0],sender)){
                server.Stop();
                var r=new BinaryReader(tls);var w=new BinaryWriter(tls);
                if(sender){
                    if(r.ReadByte()!=1)return 1;
                    w.Write((byte)1);w.Write(2);w.Write(100);
                    w.Write((byte)5);w.Write(65);w.Write(1);
                    w.Write((byte)2);w.Write(-45);w.Write(16);
                    return r.ReadByte()==7 && r.ReadInt64()==0 ? 0:2;
                }
                tls.WriteByte(1);
                if(r.ReadByte()!=1 || r.ReadInt32()!=2 || r.ReadInt32()!=100)return 3;
                w.Write((byte)7);w.Write((long)0);
                return r.ReadByte()==6 && r.ReadInt64()==0 ? 0:4;
            }
        }
    }
}
