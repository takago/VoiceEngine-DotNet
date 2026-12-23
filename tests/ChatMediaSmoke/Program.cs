using VoiceEngine.Chat;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

// Pure desktop regression tests: no Android workload, network, keys or user settings.
var article = new Uri("https://wiki.example/content/A/article");
var https = new Uri("https://wiki.example:8443/image.png");
var http = new Uri("http://wiki.example/image.png");
Require(ExternalMediaAccess.Resolve(https.AbsoluteUri, null) == https, "HTTPS requires no base");
Require(ExternalMediaAccess.Resolve(http.AbsoluteUri, null) == http, "HTTP requires no base");
Require(ExternalMediaAccess.Resolve("../I/image.png", article) == new Uri(article, "../I/image.png"), "relative image");
Require(ExternalMediaAccess.Resolve("//wiki.example/image.png", null) == new Uri("https://wiki.example/image.png"), "protocol-relative URL");
Require(ExternalMediaAccess.Resolve("image.png", null) == null, "relative URL needs a base");
Require(ExternalMediaAccess.Resolve("file:///etc/passwd", article) == null, "file URI refused");
Require(ExternalMediaAccess.Resolve("data:image/png;base64,AAAA", article) == null, "data URI refused");
Require(ExternalMediaAccess.Resolve("https://user:secret@wiki.example/image.png", null) == null, "embedded credentials refused");
Require(ExternalMediaAccess.ParseBase("https://wiki.example/?x=y") == null, "base query refused");
Require(ExternalMediaAccess.ParseBase("https://wiki.example/#fragment") == null, "base fragment refused");
ExternalMediaAccess.AllowHttp = false;
Require(!ExternalMediaAccess.Allowed(http) && ExternalMediaAccess.Allowed(https), "HTTP opt-out");
ExternalMediaAccess.AllowHttp = true;

var directory = Path.Combine(Path.GetTempPath(), "voiceengine-media-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var path = Path.Combine(directory, "media-trusted-origins.txt");
    ExternalMediaAccess.InitializeTrust(path, null);
    Require(!ExternalMediaAccess.IsTrusted(https), "strict TLS by default");
    ExternalMediaAccess.Trust(https);
    Require(ExternalMediaAccess.IsTrusted(new Uri("https://wiki.example:8443/other.png")), "same origin");
    Require(!ExternalMediaAccess.IsTrusted(new Uri("https://wiki.example/image.png")), "different port");
    Require(!ExternalMediaAccess.IsTrusted(new Uri("https://other.example:8443/image.png")), "different host");
    Require(!ExternalMediaAccess.IsTrusted(new Uri("http://wiki.example:8443/image.png")), "HTTP not a TLS exception");
    ExternalMediaAccess.InitializeTrust(path, null);
    Require(ExternalMediaAccess.IsTrusted(https), "saved permission restored");
    ExternalMediaAccess.ClearTrust();
    ExternalMediaAccess.InitializeTrust(path, null);
    Require(!ExternalMediaAccess.IsTrusted(https), "revocation persisted");
    File.Delete(path);
    ExternalMediaAccess.InitializeTrust(path, https);
    Require(ExternalMediaAccess.IsTrusted(https), "legacy origin migrated");
}
finally
{
    ExternalMediaAccess.InitializeTrust(null, null);
    Directory.Delete(directory, true);
}
Console.WriteLine("Chat media URL policy and persisted TLS exceptions: PASS");

// Shared history: streaming updates, no-op versions and bounded retention.
var history = new ChatHistory();
for (int i=0; i<ChatHistory.Limit; i++)
    Require(!history.Add("user", i.ToString()), "no trim below limit");
var v = history.Version;
history.Update(99,"user","99");
Require(history.Version==v, "unchanged text is not a new version");
Require(history.Add("AI","start"), "trim oldest at limit");
Require(history.Count==ChatHistory.Limit && history[0].Text=="1", "preserve retained entries");
history.Update(99,"AI","finished");
Require(history[99].Text=="finished" && history.Version==v+2, "stream update version");
history.Clear();
Require(history.Count==0 && history.Version==v+3, "clear version");
history.Clear();
Require(history.Version==v+3, "empty clear is a no-op");
Console.WriteLine("Shared chat history: PASS");
