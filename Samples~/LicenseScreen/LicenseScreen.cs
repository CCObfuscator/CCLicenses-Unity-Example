using System;
using System.Net.Http;
using System.Threading.Tasks;
using CCStudios.CCLicenses;
using UnityEngine;

/// <summary>
/// Asks for the key and shows the game only with a valid license.
/// Add it to an object of your first scene, and drag to "Game" the object that contains the rest, turned off.
/// </summary>
public sealed class LicenseScreen : MonoBehaviour
{
    // Values of YOUR application: console > Applications > Integration.
    //
    // Keep them in the code. In the Inspector they would be saved in the scene file, where anyone could replace the
    // address and the public key, and point the game to a fake server. None of them is secret. Never add your seller key here.
    private static readonly LicenseOptions Options = new LicenseOptions
    {
        ApiUrl = "https://YOUR-LICENSES-HOST/api/v1/",
        AppName = "YOUR_APP_NAME",
        OwnerId = "YOUR_OWNER_ID",
        PublicKey = "YOUR_PUBLIC_KEY", // 64 hex characters
        Version = "1.0.0",
        CheckEvery = 60, // seconds, below 120
    };

    private const string SavedKey = "cclicenses.key";

    [SerializeField] private GameObject game;

    private string _key = "", _message = "";
    private bool _busy;
    private LicenseGuard _guard;

    private void Start()
    {
        _key = PlayerPrefs.GetString(SavedKey, "");
        if (_key.Length > 0) SignIn(); // the key was already used on this computer: do not ask for it again
    }

    private async void SignIn()
    {
        _busy = true;
        _message = "";
        try
        {
            _guard = await LicenseGuard.StartAsync(Options, _key);
            _guard.Lost += OnLost;
            PlayerPrefs.SetString(SavedKey, _key); // remember it only after it worked
            Debug.Log($"License active until {_guard.ExpiresAt.LocalDateTime:g}");
            // Tip: keep something the game needs on the server, such as a variable or a file, and ask for it here:
            //   var settings = await _guard.Client.GetVariableAsync("settings");
            if (game != null) game.SetActive(true);
        }
        catch (LicenseException error) { _message = "Access denied: " + error.Message; }
        catch (UntrustedServerException error) { _message = "The license server cannot be trusted: " + error.Message; }
        catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException) { _message = "Could not reach the license server: " + error.Message; }
        catch (ArgumentException error) { _message = error.Message; }
        _busy = false;
    }

    private void OnLost(string reason)
    {
        // In a real game: save the progress of the player first.
        _guard = null;
        if (game != null) game.SetActive(false);
        _message = "License stopped: " + reason;
    }

    private void OnGUI()
    {
        if (_guard != null) return;
        var scale = Mathf.Max(1f, Screen.height / 720f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        GUILayout.BeginArea(new Rect((Screen.width / scale - 360) / 2, (Screen.height / scale - 220) / 2, 360, 220), GUI.skin.box);
        GUILayout.Label("License key");
        _key = GUILayout.TextField(_key, 128);
        GUI.enabled = !_busy && _key.Trim().Length > 0;
        if (GUILayout.Button(_busy ? "Checking..." : "Continue", GUILayout.Height(36))) SignIn();
        GUI.enabled = true;
        GUILayout.Label(_message);
        GUILayout.EndArea();
    }
}
