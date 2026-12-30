using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;

namespace CCStudios.CCLicenses
{
    /// <summary>
    /// Signs in and keeps checking while the game runs, so a ban, a pause or the end of the license takes effect
    /// in about a minute and not at the next start. It stays alive when you load another scene.
    /// </summary>
    public sealed class LicenseGuard : MonoBehaviour
    {
        private const int AllowedNetworkFailures = 5;

        private LicenseOptions _options;
        private string _key, _hwid, _programHash;
        private double _nextCheck = double.MaxValue;
        private int _failures;

        /// <summary>Called once, in the main thread, when the game must stop working.</summary>
        public event Action<string> Lost;

        /// <summary>Use it to read variables, download files or write logs.</summary>
        public CCLicensesClient Client { get; private set; }

        public DateTimeOffset ExpiresAt { get; private set; }

        /// <summary>Throws if the license is not valid or the server cannot be reached. Do not start the game without it.</summary>
        public static async Task<LicenseGuard> StartAsync(LicenseOptions options, string key)
        {
            var client = new CCLicensesClient(options);
            var holder = new GameObject("CCLicenses");
            DontDestroyOnLoad(holder);
            var guard = holder.AddComponent<LicenseGuard>();
            guard.Client = client;
            guard._options = options;
            guard._key = key.Trim();
            guard._hwid = Hardware.Id(options.AppName);
            guard._programHash = ProgramFile.Hash();
            try
            {
                await guard.SignInAsync();
                return guard;
            }
            catch
            {
                Destroy(holder);
                throw;
            }
        }

        private async Task SignInAsync()
        {
            await Client.HelloAsync(_programHash);
            ReadExpiry(await Client.LicenseAsync(_key, _hwid));
            await Client.RegisterDeviceAsync();
            _nextCheck = Time.realtimeSinceStartupAsDouble + _options.CheckEvery;
        }

        private async void Update()
        {
            if (Time.realtimeSinceStartupAsDouble < _nextCheck) return;
            _nextCheck = double.MaxValue; // until this check ends
            try
            {
                try { ReadExpiry(await Client.CheckAsync()); }
                // The session may just have ended. A new sign-in tells whether the license is still good.
                catch (Exception error) when (!(error is UntrustedServerException)) { await SignInAsync(); }
                _failures = 0;
            }
            catch (Exception error)
            {
                if (this == null) return; // the game was closing
                var isNetwork = error is HttpRequestException || error is TaskCanceledException;
                if (!isNetwork || ++_failures >= AllowedNetworkFailures)
                {
                    Lost?.Invoke(error.Message);
                    Destroy(gameObject);
                    return;
                }
            }
            _nextCheck = Time.realtimeSinceStartupAsDouble + _options.CheckEvery;
        }

        private void ReadExpiry(Answer answer) =>
            ExpiresAt = DateTimeOffset.FromUnixTimeSeconds(answer.info.subscriptions.Max(subscription => long.Parse(subscription.expiry)));

        private void OnDestroy() => Client.Dispose();
    }
}
