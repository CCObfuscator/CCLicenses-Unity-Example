# CCLicenses example for Unity

A Unity package that shows your game only to players with a valid CCLicenses license, with a sample screen that asks for the key.

Requires Unity 2021.3 or newer. There is nothing else to install. It is made for Windows, and it also works on Linux, macOS,
Android and iOS with fewer hardware parts. It does not work on WebGL: in a browser, check the license on your server.

## Set it up

1. In the CCLicenses console, create an application and generate a license key to test with.
2. In Unity, open **Window > Package Manager > + > Add package from git URL** and paste:

```
https://github.com/CCObfuscator/CCLicenses-Unity-Example.git
```

3. In the page of the package, open **Samples** and import **License screen**.
4. Open **Applications > Integration** in the console and copy the values into `LicenseScreen.cs`: API address, application name, Owner ID and public key.
5. Add `LicenseScreen` to an object of your first scene. Put the rest of the game in another object, turn it off, and drag it to **Game**.
6. Press Play and enter the test key.

These values are not secret, but they must be in the code. In the Inspector they would be saved in the scene file, where they
could be replaced to point the game to a fake server.

> **Never put the seller key in the game.** It can create and delete licenses. It belongs only on your own server.

## What it does

- Signs every request with a key created for that session, and checks the signature of every answer with the public key of your application. A fake server cannot approve a license.
- Links the license to the computer with CC-HWID, explained below.
- Checks the license again every minute. A ban, a pause or the end of the license stops the game while it is running.
- Keeps working through short connection problems, but does not start without checking the license.
- Sends the hash of the code of the game, so you can reject modified copies.

## CC-HWID: the hardware ID

A single identifier, such as the Windows machine GUID, changes when the system is reinstalled and is easy to edit.
[`Hardware.cs`](Runtime/Hardware.cs) reads several independent parts instead: system board, motherboard, disks, memory, processor,
graphics card, network card and operating system.

- Each part is hashed together with the name of your application. Serial numbers never leave the computer.
- The server compares the parts. While at least 60% of their weight matches, it is the same computer: a new disk, more memory or a reinstalled system do not need a reset. Each accepted change is remembered and shown in the history of the license.
- Nothing is stored on the computer, so there is nothing to delete to look like a new one.
- It does not need administrator rights.

If you replace almost everything at once, reset the device from the console.

Linux does not show all the parts to a game. Android, iOS and macOS show none: there, the identifier that Unity gives is used,
and it must match exactly.

## Use your own screen

The sample screen is simple on purpose. The package only needs these lines:

```csharp
var guard = await LicenseGuard.StartAsync(options, key); // throws if the license is not valid
guard.Lost += reason => { /* save the progress and go back to the license screen */ };
var settings = await guard.Client.GetVariableAsync("settings");
```

`Lost` is called in the main thread. `LicenseGuard` stays alive when you load another scene.

## Before you give it to customers

- Build with **IL2CPP** (Player Settings > Scripting Backend). With Mono, the code of the game is in `Assembly-CSharp.dll` and can be read and changed easily.
- Keep something that the game needs on the server, such as a variable or a file, and ask for it after signing in.

## Program hash

1. Build the game. If you protect or sign it, do that first.
2. In **App settings > Program hash**, choose the file with your code: `GameAssembly.dll` with IL2CPP, or `<game>_Data/Managed/Assembly-CSharp.dll` with Mono. Its hash is calculated in your browser.
3. Turn the check on.

In the editor and on phones the hash is empty, so with the check on they cannot sign in. Keep a separate application in the
console for your tests. A modified game can lie about its own hash, so use this together with code protection.

## Files

| File | What it is |
|---|---|
| [`Samples~/LicenseScreen/LicenseScreen.cs`](Samples~/LicenseScreen/LicenseScreen.cs) | The values of your application and the screen |
| [`Runtime/LicenseGuard.cs`](Runtime/LicenseGuard.cs) | Signs in and checks again every minute |
| [`Runtime/CCLicensesClient.cs`](Runtime/CCLicensesClient.cs) | Client for the CCLicenses API |
| [`Runtime/Ed25519.cs`](Runtime/Ed25519.cs) | Ed25519 signatures |
| [`Runtime/Hardware.cs`](Runtime/Hardware.cs) | CC-HWID hardware ID |
| [`Runtime/ProgramFile.cs`](Runtime/ProgramFile.cs) | Program hash |

## Other examples

[C#](https://github.com/CCObfuscator/CCLicenses-CSharp-Example) · [WPF](https://github.com/CCObfuscator/CCLicenses-WPF-Example) · [VB.NET](https://github.com/CCObfuscator/CCLicenses-VBNet-Example) · [C++](https://github.com/CCObfuscator/CCLicenses-Cpp-Example) · [Rust](https://github.com/CCObfuscator/CCLicenses-Rust-Example) · [Go](https://github.com/CCObfuscator/CCLicenses-Go-Example) · [Java and Minecraft plugins](https://github.com/CCObfuscator/CCLicenses-Java-Example) · [Python](https://github.com/CCObfuscator/CCLicenses-Python-Example) · [JavaScript (Node.js)](https://github.com/CCObfuscator/CCLicenses-JavaScript-Example) · [TypeScript](https://github.com/CCObfuscator/CCLicenses-TypeScript-Example) · [React (Electron)](https://github.com/CCObfuscator/CCLicenses-React-Example) · [Vue (Electron)](https://github.com/CCObfuscator/CCLicenses-Vue-Example) · [PHP](https://github.com/CCObfuscator/CCLicenses-PHP-Example) · [Ruby](https://github.com/CCObfuscator/CCLicenses-Ruby-Example) · [Perl](https://github.com/CCObfuscator/CCLicenses-Perl-Example) · [Lua](https://github.com/CCObfuscator/CCLicenses-Lua-Example) · [Discord bot that needs a license](https://github.com/CCObfuscator/CCLicenses-DiscordBot-Example) · [Discord bot to sell and manage licenses](https://github.com/CCObfuscator/CCLicenses-SellerBot-Example)

## About

CCLicenses is part of **CCStudios**. To make your program harder to modify, protect it before you publish it with our own tool, [CCObfuscator](https://ccobfuscator.com/), which protects .NET programs.

License: [MIT](LICENSE). You can use this code in your own commercial programs.
