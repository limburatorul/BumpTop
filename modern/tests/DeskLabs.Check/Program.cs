// What decides whether a downloaded file is run: dotnet run --project tests\DeskLabs.Check
using System.Security.Cryptography;
using System.Text.Json;
using DeskLabs;

int wrong = 0;
void Check(bool good, string what) { Console.WriteLine($"{(good ? "ok  " : "BAD ")} {what}"); if (!good) wrong++; }
bool Refused(string json) { try { Updater.Parse(json); return false; } catch (Exception ex) when (Updater.Failed(ex)) { return true; } }

byte[] setup = [.. Enumerable.Range(0, 5000).Select(n => (byte)n)];
string sha = Convert.ToHexString(SHA256.HashData(setup)).ToLowerInvariant();
string Json(string tag = "v9.1.0", string name = "DeskLabs-v9.1.0-setup.exe", string repo = "limburatorul/desk-labs", string? digest = null, long size = 5000) =>
    JsonSerializer.Serialize(new { tag_name = tag, assets = new[] { new { name, browser_download_url = $"https://github.com/{repo}/releases/download/{tag}/{name}", digest = digest ?? "sha256:" + sha, size } } });

var release = Updater.Parse(Json());
Check(release.Version == new Version(9, 1, 0) && release.Sha256 == sha && release.Size == 5000, "a good release is read");
Check(Refused(Json(tag: "latest")), "a tag that is no version: refused");
Check(Refused(Json(name: "Other-setup.exe")), "no installer: refused");
Check(Refused(Json(repo: "someone/desk-labs")), "an installer from another repository: refused");
Check(Refused(Json(digest: "")) && Refused(Json(digest: "sha256:" + new string('z', 64))), "no SHA-256: refused");
Check(Refused(Json(size: 0)), "no size: refused");
Check(Refused("{}") && Refused("no json"), "an odd answer: refused");

string file = Path.GetTempFileName();
File.WriteAllBytes(file, setup);
using (var open = await Updater.Open(file, release)) Check(open is not null, "the published file is taken");
setup[100] ^= 1;
File.WriteAllBytes(file, setup);
Check(await Updater.Open(file, release) is null && !File.Exists(file), "one byte changed: refused and deleted");

Console.WriteLine(wrong == 0 ? "All good." : $"{wrong} wrong.");
return wrong;
