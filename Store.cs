using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Fieldwork;

internal static class Store
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fieldwork");
    private static string FileName(Session? session) => session?.StudentId.ToString("N") ?? "local";

    private static T? Read<T>(string key) where T : class
    {
        var path = Path.Combine(Root, key + ".dat");
        if (!File.Exists(path)) return null;
        var data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<T>(data, Api.Json) ?? throw new InvalidDataException();
    }

    private static void Write(string key, object value)
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, key + ".dat");
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(value, Api.Json), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path + ".new", bytes);
        File.Move(path + ".new", path, true);
    }

    public static Workspace Load(Session? session) => Read<Workspace>(FileName(session)) ?? new();
    public static void Save(Session? session, Workspace data) => Write(FileName(session), data);
    public static Session? Restore() => Read<Session>("session");
    public static void Remember(Session? session)
    {
        if (session == null) File.Delete(Path.Combine(Root, "session.dat"));
        else Write("session", session);
    }
}
