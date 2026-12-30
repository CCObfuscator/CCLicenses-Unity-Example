using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace CCStudios.CCLicenses
{
    /// <summary>The server answered, and the answer is no: wrong key, expired, banned, other computer...</summary>
    public sealed class LicenseException : Exception
    {
        public LicenseException(string message) : base(message) { }
    }

    /// <summary>The answer cannot be trusted. Treat it as an attack, never as a network problem.</summary>
    public sealed class UntrustedServerException : Exception
    {
        public UntrustedServerException(string message) : base(message) { }
    }

    /// <summary>Values of YOUR application: console > Applications > Integration. None of them is secret.</summary>
    public sealed class LicenseOptions
    {
        public string ApiUrl;
        public string AppName;
        public string OwnerId;
        /// <summary>64 hex characters.</summary>
        public string PublicKey;
        /// <summary>Sent when connecting. "Minimum client build" in App settings can reject old versions.</summary>
        public string Version = "1.0.0";
        /// <summary>Seconds between checks while the game runs. Must stay below 120.</summary>
        public float CheckEvery = 60;
    }

#pragma warning disable 0649 // JsonUtility fills these fields
    [Serializable]
    public sealed class Answer
    {
        public bool success;
        public string message, ownerid, n, sid, url;
        public UserInfo info;
    }

    [Serializable]
    public sealed class UserInfo
    {
        public string username;
        public Subscription[] subscriptions;
    }

    [Serializable]
    public sealed class Subscription
    {
        public string subscription, key, expiry, level;
    }
#pragma warning restore 0649

    /// <summary>
    /// Client for the CCLicenses API v1. Each session creates its own Ed25519 key pair and signs every request;
    /// every answer must be signed with the key of your application.
    /// </summary>
    public sealed class CCLicensesClient : IDisposable
    {
        private readonly HttpClient _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        private readonly SemaphoreSlim _oneAtATime = new SemaphoreSlim(1, 1); // each request uses the nonce of the previous answer
        private readonly LicenseOptions _options;
        private readonly byte[] _serverKey;
        private Ed25519.KeyPair _sessionKey;
        private string _sessionId = "", _nonce = "";
        private long _counter;

        public CCLicensesClient(LicenseOptions options)
        {
            var address = new Uri(options.ApiUrl);
            if (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback) throw new ArgumentException("The API address must use https.");
            if (options.PublicKey.Length != 64) throw new ArgumentException("Set the 64-character public key of your application.");
            _options = options;
            _serverKey = FromHex(options.PublicKey);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("CCLicenses-Unity/1.0");
        }

        /// <summary>Opens a session. It does not grant access by itself: sign in afterwards.</summary>
        public async Task HelloAsync(string programHash = "")
        {
            await _oneAtATime.WaitAsync();
            try
            {
                _sessionKey = new Ed25519.KeyPair();
                _counter = 0;
                var answer = await PostAsync(new Dictionary<string, string> { ["type"] = "hello", ["cver"] = _options.Version, ["chash"] = programHash });
                _sessionId = answer.sid;
            }
            finally { _oneAtATime.Release(); }
        }

        /// <summary>Signs in with a license key. The first time, the key is activated for this computer.</summary>
        public Task<Answer> LicenseAsync(string key, string hwid) => CallAsync("license", ("key", key), ("hwid", hwid));

        /// <summary>Creates a user with a password, using a key nobody has used.</summary>
        public Task<Answer> RegisterAsync(string username, string password, string key, string hwid) =>
            CallAsync("register", ("username", username), ("pass", password), ("key", key), ("hwid", hwid));

        public Task<Answer> LoginAsync(string username, string password, string hwid, string twoFactorCode = "") =>
            CallAsync("login", ("username", username), ("pass", password), ("hwid", hwid), ("code", twoFactorCode));

        /// <summary>Asks again if the license is still valid.</summary>
        public Task<Answer> CheckAsync() => CallAsync("check");

        /// <summary>Counts this computer against "Devices per user".</summary>
        public Task<Answer> RegisterDeviceAsync() => CallAsync("device");

        /// <summary>Reads a value you created in console > Variables.</summary>
        public async Task<string> GetVariableAsync(string id) => (await CallAsync("var", ("varid", id))).message;

        /// <summary>Downloads a file you added in console > Files. The link works once.</summary>
        public async Task<byte[]> DownloadFileAsync(string id) => await _http.GetByteArrayAsync((await CallAsync("file", ("fileid", id))).url);

        public Task<Answer> LogAsync(string message) => CallAsync("log", ("message", message));

        public Task<Answer> LogoutAsync() => CallAsync("logout");

        public void Dispose() => _http.Dispose();

        private async Task<Answer> CallAsync(string type, params (string Name, string Value)[] fields)
        {
            if (_sessionId.Length == 0) throw new InvalidOperationException("Call HelloAsync first.");
            await _oneAtATime.WaitAsync();
            try
            {
                var body = string.Join("&", fields.Select(field => Uri.EscapeDataString(field.Name) + "=" + Uri.EscapeDataString(field.Value)));
                var counter = (++_counter).ToString(CultureInfo.InvariantCulture);
                // These six lines, in this order, are what the server verifies.
                var message = string.Join("\n", "CCL1", type, _sessionId, counter, _nonce, Sha256(Encoding.UTF8.GetBytes(body)));
                var signature = ToHex(_sessionKey.Sign(Encoding.UTF8.GetBytes(message)));
                return await PostAsync(new Dictionary<string, string> { ["type"] = type, ["sid"] = _sessionId, ["ctr"] = counter, ["n"] = _nonce, ["sig"] = signature, ["p"] = body });
            }
            finally { _oneAtATime.Release(); }
        }

        private async Task<Answer> PostAsync(Dictionary<string, string> form)
        {
            form["app"] = _options.AppName;
            form["ownerid"] = _options.OwnerId;
            form["cpub"] = ToHex(_sessionKey.PublicKey);
            using (var response = await _http.PostAsync(_options.ApiUrl, new FormUrlEncodedContent(form)))
            {
                var raw = await response.Content.ReadAsByteArrayAsync();
                var timestamp = Header(response, "x-signature-timestamp");
                var signature = Header(response, "x-signature-ed25519");
                // An unsigned 5xx comes from a proxy or a server that is down: a connection problem, not an answer.
                if ((int)response.StatusCode >= 500 && signature.Length == 0) throw new HttpRequestException($"The license server is not available ({(int)response.StatusCode}).");
                if (Encoding.UTF8.GetString(raw) == "CC_INVALID_APP") throw new LicenseException("Application not found. Check AppName and OwnerId.");

                // Verify the exact bytes received, before reading anything from them.
                Verify(timestamp, signature, raw);
                var answer = JsonUtility.FromJson<Answer>(Encoding.UTF8.GetString(raw));
                if (answer.ownerid != _options.OwnerId) throw new UntrustedServerException("The answer belongs to another application.");
                if (!string.IsNullOrEmpty(answer.n)) _nonce = answer.n;
                if (!answer.success) throw new LicenseException(answer.message);
                return answer;
            }
        }

        private void Verify(string timestamp, string signature, byte[] body)
        {
            if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || signature.Length != 128) throw new UntrustedServerException("The answer is not signed.");
            // An old answer could have been recorded while the license was still valid.
            if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - seconds) > 60) throw new UntrustedServerException("The answer is too old. Check the date and time of this computer.");
            if (!Ed25519.Verify(FromHex(signature), Encoding.ASCII.GetBytes(timestamp).Concat(body).ToArray(), _serverKey)) throw new UntrustedServerException("The signature of the answer is not valid.");
        }

        private static string Header(HttpResponseMessage response, string name) => response.Headers.TryGetValues(name, out var values) ? values.First() : "";

        internal static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return ToHex(sha.ComputeHash(bytes));
        }

        private static string ToHex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

        private static byte[] FromHex(string hex)
        {
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                if (!byte.TryParse(hex.Substring(2 * i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i])) return new byte[0];
            return bytes;
        }
    }
}
