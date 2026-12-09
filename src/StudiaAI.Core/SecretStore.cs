using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StudiaAI.Core;

/// <summary>
/// 便携密钥库:主密码 → PBKDF2-HMAC-SHA256(随机salt,迭代数写入文件) → AES-256-GCM(随机12字节nonce,认证加密)。
/// 不使用 DPAPI,因此可在不同电脑解密。注意:BCL 无 Argon2id;PBKDF2 为折中,需安全审查确认迭代数与升级路径。
/// </summary>
public sealed class PasswordSecretStore : ISecretStore
{
    public const int DefaultIterations = 600_000;
    readonly string _path;
    byte[]? _key; byte[] _salt = Array.Empty<byte>(); int _iter = DefaultIterations;
    Dictionary<string, string> _data = new();
    public bool IsUnlocked => _key != null;
    public PasswordSecretStore(string path) => _path = path;
    public bool Exists => File.Exists(_path);

    sealed record FileModel(int V, int Iter, string Salt, string Verify, Dictionary<string, string> Items);

    public void Unlock(string password)
    {
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("主密码不能为空");
        if (File.Exists(_path))
        {
            var m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path))!;
            _salt = Convert.FromBase64String(m.Salt); _iter = m.Iter;
            var key = Derive(password, _salt, _iter);
            try { Decrypt(key, m.Verify); }   // 校验口令:GCM tag 失败即口令错误
            catch (CryptographicException) { throw new UnauthorizedAccessException("主密码错误"); }
            _key = key; _data = m.Items;
        }
        else
        {
            _salt = RandomNumberGenerator.GetBytes(16); _iter = DefaultIterations;
            _key = Derive(password, _salt, _iter); Save();
        }
    }
    public void Lock() { if (_key != null) CryptographicOperations.ZeroMemory(_key); _key = null; }

    public void Set(string name, string secret) { Need(); _data[name] = Encrypt(_key!, secret); Save(); }
    public string? Get(string name) { Need(); return _data.TryGetValue(name, out var v) ? Decrypt(_key!, v) : null; }
    public void Remove(string name) { Need(); if (_data.Remove(name)) Save(); }

    void Need() { if (_key == null) throw new InvalidOperationException("密钥库未解锁"); }
    static byte[] Derive(string pw, byte[] salt, int iter) => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pw), salt, iter, HashAlgorithmName.SHA256, 32);

    static string Encrypt(byte[] key, string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12); var pt = Encoding.UTF8.GetBytes(plain);
        var ct = new byte[pt.Length]; var tag = new byte[16];
        using var g = new AesGcm(key, 16); g.Encrypt(nonce, pt, ct, tag);
        return Convert.ToBase64String(nonce.Concat(tag).Concat(ct).ToArray());
    }
    static string Decrypt(byte[] key, string b64)
    {
        var all = Convert.FromBase64String(b64);
        var nonce = all[..12]; var tag = all[12..28]; var ct = all[28..]; var pt = new byte[ct.Length];
        using var g = new AesGcm(key, 16); g.Decrypt(nonce, ct, tag, pt);
        return Encoding.UTF8.GetString(pt);
    }
    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var m = new FileModel(1, _iter, Convert.ToBase64String(_salt), Encrypt(_key!, "studiaai-verify"), _data);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(m)); File.Move(tmp, _path, true);
    }
}

public static class LogSanitizer
{
    static readonly System.Text.RegularExpressions.Regex K = new(@"(?i)(bearer\s+|api[_-]?key[""'\s:=]+|sk-)[A-Za-z0-9_\-\.]{6,}");
    public static string Redact(string s) => K.Replace(s ?? "", m => m.Groups[1].Value + "***");
}
