using System.Net.WebSockets;

namespace VoiceEngine.Core.Realtime;

/// <summary>Shared standard WebSocket connection factory; no motion protocol dependency.</summary>
public static class VoiceWebSocketTransport
{
    public static ClientWebSocket Create(string key,bool skipTls)
    {
        var ws=new ClientWebSocket();if(!string.IsNullOrWhiteSpace(key))ws.Options.SetRequestHeader("Authorization","Bearer "+key.Trim());
        if(skipTls)ws.Options.RemoteCertificateValidationCallback=(_,_,_,_)=>true;
        return ws;
    }
    public static async Task<WebSocket> ConnectStandardAsync(Uri uri,string key,bool skipTls,CancellationToken ct)
    {
        var ws=Create(key,skipTls);
        try{await ws.ConnectAsync(uri,ct).ConfigureAwait(false);return ws;}
        catch{ws.Dispose();throw;}
    }
}
