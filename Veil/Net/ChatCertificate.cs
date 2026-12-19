using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace Veil.Net;

/// <summary>
///     The TLS certificate the local chat proxy presents to the Riot Client.
///     Downloaded from the configured URL, checked, and cached in %AppData%\Veil.
///     A cached certificate is used straight away and a fresh copy is fetched in the background,
///     so a renewed or re-issued certificate reaches every user on their next reconnect.
/// </summary>
internal static class ChatCertificate
{
    private static readonly string CachePath = Path.Combine(AppInfo.DataDir, "chat-certificate.pfx");
    private static readonly TimeSpan UseCacheWithout = TimeSpan.FromDays(3);

    public static async Task<X509Certificate2?> GetAsync(string url, string domain, Action<X509Certificate2> onRefreshed)
    {
        var cached = TryLoad(ReadCache(), domain, "cached");
        if (cached is not null && cached.NotAfter - DateTime.Now > UseCacheWithout)
        {
            Log.Info($"Using cached chat certificate (valid until {cached.NotAfter:yyyy-MM-dd}).");
            _ = Task.Run(async () =>
            {
                var fresh = await DownloadAsync(url, domain).ConfigureAwait(false);
                if (fresh is not null && fresh.Thumbprint != cached.Thumbprint)
                    onRefreshed(fresh);
            });
            return cached;
        }

        var downloaded = await DownloadAsync(url, domain).ConfigureAwait(false);
        if (downloaded is not null)
            return downloaded;

        // A cached certificate that is still valid beats not starting at all.
        if (cached is not null && cached.NotAfter > DateTime.Now)
        {
            Log.Info($"Falling back to cached certificate (valid until {cached.NotAfter:yyyy-MM-dd}).");
            return cached;
        }

        return null;
    }

    private static async Task<X509Certificate2?> DownloadAsync(string url, string domain)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.Name, AppInfo.Version));
            var bytes = await http.GetByteArrayAsync(url).ConfigureAwait(false);

            // Only replace the cache with something that will actually work.
            var certificate = TryLoad(bytes, domain, "downloaded");
            if (certificate is null)
                return null;

            Directory.CreateDirectory(AppInfo.DataDir);
            File.WriteAllBytes(CachePath, bytes);
            Log.Info($"Downloaded chat certificate (valid until {certificate.NotAfter:yyyy-MM-dd}).");
            return certificate;
        }
        catch (Exception e)
        {
            Log.Warn($"Certificate download failed: {e.Message}");
            return null;
        }
    }

    /// <summary>Loads a PFX and returns its server certificate if it has a private key, is valid now and covers the domain.</summary>
    private static X509Certificate2? TryLoad(byte[]? pfx, string domain, string what)
    {
        if (pfx is null)
            return null;

        try
        {
            var collection = new X509Certificate2Collection();
            collection.Import(pfx, null, X509KeyStorageFlags.UserKeySet);
            var leaf = collection.Cast<X509Certificate2>().FirstOrDefault(c => c.HasPrivateKey);

            string? problem = null;
            if (leaf is null)
                problem = "it has no private key";
            else if (leaf.NotAfter <= DateTime.Now || leaf.NotBefore > DateTime.Now)
                problem = $"it is only valid {leaf.NotBefore:yyyy-MM-dd} to {leaf.NotAfter:yyyy-MM-dd}";
            else if (!Covers(leaf, domain))
                problem = $"it isn't for {domain}";

            if (problem is not null)
            {
                Log.Warn($"Ignoring {what} chat certificate: {problem}.");
                return null;
            }

            InstallIntermediates(collection);
            return leaf;
        }
        catch (Exception e)
        {
            Log.Warn($"The {what} chat certificate is unreadable: {e.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Windows only sends the chain it can build from its own stores, so put the intermediate
    ///     certificates from the PFX into the user's intermediate store (no prompt, no admin needed).
    ///     Root certificates are never installed.
    /// </summary>
    private static void InstallIntermediates(X509Certificate2Collection collection)
    {
        try
        {
            var intermediates = collection.Cast<X509Certificate2>()
                .Where(c => !c.HasPrivateKey && c.Subject != c.Issuer)
                .ToList();
            if (intermediates.Count == 0)
                return;

            using var store = new X509Store(StoreName.CertificateAuthority, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            foreach (var certificate in intermediates)
            {
                if (store.Certificates.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, false).Count == 0)
                    store.Add(certificate);
            }
        }
        catch (Exception e)
        {
            Log.Warn($"Could not add intermediate certificates: {e.Message}");
        }
    }

    private static bool Covers(X509Certificate2 certificate, string domain)
    {
        var names = SubjectAltDnsNames(certificate).ToList();
        if (names.Count == 0)
            names.Add(certificate.GetNameInfo(X509NameType.DnsName, false));

        return names.Any(name =>
            string.Equals(name, domain, StringComparison.OrdinalIgnoreCase) ||
            (name.StartsWith("*.", StringComparison.Ordinal) &&
             domain.IndexOf('.') > 0 &&
             string.Equals(name.Substring(2), domain.Substring(domain.IndexOf('.') + 1), StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Reads dNSName entries straight from the subjectAltName extension (independent of the Windows language).</summary>
    private static System.Collections.Generic.IEnumerable<string> SubjectAltDnsNames(X509Certificate2 certificate)
    {
        var extension = certificate.Extensions["2.5.29.17"];
        if (extension is null)
            yield break;

        var data = extension.RawData;
        var pos = 0;
        if (data.Length < 2 || data[pos++] != 0x30)
            yield break;
        var end = ReadLength(data, ref pos) + pos;

        while (pos < end && pos < data.Length)
        {
            var tag = data[pos++];
            var length = ReadLength(data, ref pos);
            if (length < 0 || pos + length > data.Length)
                yield break;
            if (tag == 0x82) // [2] dNSName
                yield return Encoding.ASCII.GetString(data, pos, length);
            pos += length;
        }
    }

    private static int ReadLength(byte[] data, ref int pos)
    {
        if (pos >= data.Length)
            return -1;
        int first = data[pos++];
        if (first < 0x80)
            return first;

        var count = first & 0x7F;
        if (count > 3 || pos + count > data.Length)
            return -1;
        var length = 0;
        for (var i = 0; i < count; i++)
            length = (length << 8) | data[pos++];
        return length;
    }

    private static byte[]? ReadCache()
    {
        try
        {
            return File.Exists(CachePath) ? File.ReadAllBytes(CachePath) : null;
        }
        catch
        {
            return null;
        }
    }
}
