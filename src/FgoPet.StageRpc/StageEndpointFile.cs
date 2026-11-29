using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace FgoPet.StageRpc;

internal sealed class StageEndpointFile : IDisposable
{
    private readonly FileStream ownership;
    private readonly string path;
    private bool published;

    internal StageEndpointFile(string root)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("The stage root must be absolute.", nameof(root));
        var runtime = Path.Combine(root, "runtime");
        Directory.CreateDirectory(runtime);
        if (new DirectoryInfo(runtime).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The stage runtime directory must not be a reparse point.");
        path = Path.Combine(runtime, "stage-endpoint.json");
        ownership = new FileStream(Path.Combine(runtime, ".stage-endpoint.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    internal void Publish(Uri baseUri, Uri eventsUri, string token)
    {
        using var user = WindowsIdentity.GetCurrent();
        var sid = user.User ?? throw new InvalidOperationException("Current Windows user SID is unavailable.");
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
        var temporary = new FileInfo(path + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = temporary.Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
                       4096, FileOptions.None, security))
            {
                JsonSerializer.Serialize(stream, new
                {
                    protocolVersion = StageProtocol.Version,
                    baseUrl = baseUri.GetLeftPart(UriPartial.Authority),
                    wsUrl = eventsUri.AbsoluteUri,
                    token,
                    pid = Environment.ProcessId,
                    startedAtUtc = DateTimeOffset.UtcNow,
                });
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary.FullName, path, overwrite: true);
            published = true;
        }
        finally
        {
            temporary.Delete();
        }
    }

    public void Dispose()
    {
        try { if (published) File.Delete(path); }
        finally { ownership.Dispose(); }
    }
}
