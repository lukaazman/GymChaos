using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Contract for the player look, in edit mode: outfit textures, height scale,
/// save round trip and version-2 migration, and the host-side sanitizing of
/// names and looks from the network.
/// Logs GYMCHAOS_PLAYER_CUSTOMIZE_OK or _FAILED and exits non-zero on failure.
/// </summary>
public static class GymChaosPlayerCustomizeVerifier
{
    [MenuItem("Tools/GymChaos/Run Player Customize Verification")]
    public static void Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "GymChaosCustomize-" + Guid.NewGuid().ToString("N"));
        try
        {
            VerifyStyles();
            VerifySaves(directory);
            VerifyNet();
            VerifyNames();
            Debug.Log($"GYMCHAOS_PLAYER_CUSTOMIZE_OK save=roundtrip migration=v5 net=sanitized");
            GymChaosVerifierExit.Quit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("GYMCHAOS_PLAYER_CUSTOMIZE_FAILED " + exception);
            GymChaosVerifierExit.Quit(1);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // One body (the scan), its cloth shells and the height as a uniform scale.
    private static void VerifyStyles()
    {
        foreach (GymTopStyle top in new[] { GymTopStyle.Oversized, GymTopStyle.Onyx })
            foreach (GymShirtColor color in Enum.GetValues(typeof(GymShirtColor)))
                Require(Resources.Load<Texture2D>(PlayerCosmeticLoadout.GetOutfitTexturePath(top, color)) != null,
                    "DEFAULT outfit texture missing " + top + "/" + color);
        Require(Mathf.Abs(PlayerAppearance.HeightScale(new GymCharacterSave { heightCm = 160 }) - 160f / 180f) < 1e-4f,
            "DEFAULT height scale");
        Require(Mathf.Abs(PlayerAppearance.HeightScale(new GymCharacterSave { heightCm = 200 }) - 200f / 180f) < 1e-4f,
            "height scale must run to 200 cm");
    }

    private static void VerifySaves(string directory)
    {
        Directory.CreateDirectory(directory);
        var repository = new GymSaveRepository(directory, GymClassCatalog.All.Select(c => c.id));
        var look = new GymCharacterSave
        {
            username = "Squat Queen", gender = 1, heightCm = 172, skinTone = 5, hair = 4, hairColor = 2, facialHair = 0
        };
        GymCharacterSave save = GymCharacterSave.New("cardio", look);
        repository.Write(save.slotId, repository.Serialize(save));
        GymSaveReadResult read = repository.Read(save.slotId);
        Require(read.Success, "round trip failed: " + read.Message);
        GymCharacterSave back = read.Data;
        Require(back.username == "Squat Queen" && back.gender == 1 && back.heightCm == 172 && back.skinTone == 5 &&
            back.hair == 4 && back.hairColor == 2 && back.facialHair == 0 && back.version == GymCharacterSave.CurrentVersion,
            "look did not survive the round trip");

        // A version 2 file has no look. Before the two looks split it opened the
        // create screen; now it loads as the one standard character instead.
        string id = Guid.NewGuid().ToString("N");
        string now = DateTime.UtcNow.ToString("O");
        string payload = "{\"version\":2,\"slotId\":\"" + id + "\",\"classId\":\"strongman\",\"createdUtc\":\"" + now +
            "\",\"savedUtc\":\"" + now + "\",\"hasWorld\":true,\"progression\":{\"level\":3}}";
        File.WriteAllText(Path.Combine(directory, id + ".json"), GymChaosClassSessionVerifier.Envelope(payload));
        GymSaveReadResult legacy = repository.Read(id);
        Require(legacy.Success && legacy.Data.IsCustomized &&
            legacy.Data.username == GymCharacterSave.LegacyName && legacy.Data.classId == "strongman" &&
            legacy.Data.gender == 0 && legacy.Data.heightCm == PlayerAppearance.DefaultMaleHeight &&
            legacy.Data.version == GymCharacterSave.CurrentVersion,
            "a pre-split save did not migrate to the standard character");
        legacy.Data.CopyLook(look);
        repository.Write(id, repository.Serialize(legacy.Data));
        Require(repository.Read(id).Data.username == "Squat Queen" && repository.Read(id).Data.classId == "strongman",
            "migrated look was not written");

        // Out-of-range values on disk are clamped; a pre-split file takes the
        // standard character, name included.
        string bad = Guid.NewGuid().ToString("N");
        string badPayload = "{\"version\":3,\"slotId\":\"" + bad + "\",\"classId\":\"cardio\",\"createdUtc\":\"" + now +
            "\",\"savedUtc\":\"" + now + "\",\"username\":\"<b>\",\"gender\":7,\"heightCm\":999,\"skinTone\":-3," +
            "\"hair\":42,\"hairColor\":9,\"facialHair\":-1,\"progression\":{}}";
        File.WriteAllText(Path.Combine(directory, bad + ".json"), GymChaosClassSessionVerifier.Envelope(badPayload));
        GymCharacterSave clamped = repository.Read(bad).Data;
        Require(clamped != null && clamped.username == GymCharacterSave.LegacyName &&
            clamped.gender == 0 && clamped.heightCm == PlayerAppearance.DefaultMaleHeight &&
            clamped.skinTone == 2, "a pre-split file did not take the standard character");
    }

    private static void VerifyNet()
    {
        GymCharacterSave save = GymCharacterSave.New("powerlifting", new GymCharacterSave
        {
            username = "Deadlift Dan", gender = 0, heightCm = 190, skinTone = 3, hair = 2, hairColor = 1, facialHair = 3
        });
        Require(GymNetCharacter.TryValidate(GymNetCharacter.ToJson(save), out GymCharacterSave clean, out string reason),
            "valid character rejected: " + reason);
        Require(clean.username == "Deadlift Dan" && clean.heightCm == 190 && clean.facialHair == 3,
            "host lost the guest's look");

        var hostile = new GymNetLook
        {
            name = "<color=red>X</color>" + new string('A', 40), gender = 9, heightCm = -5, skinTone = 99,
            hair = -2, hairColor = 77, facialHair = 12
        };
        GymCharacterSave cleaned = GymNetCharacter.CleanLook(hostile);
        Require(cleaned.username.Length >= PlayerAppearance.NameMin && cleaned.username.Length <= PlayerAppearance.NameMax &&
            cleaned.username.IndexOfAny(new[] { '<', '>', '=', '/' }) < 0, "hostile name passed: " + cleaned.username);
        Require(cleaned.gender == 1 && cleaned.heightCm == PlayerAppearance.DefaultFemaleHeight && cleaned.skinTone == 5 &&
            cleaned.hair == 0 && cleaned.hairColor == 5 && cleaned.facialHair == PlayerAppearance.FacialHairNames.Length - 1,
            "hostile look was not clamped");
        Require(GymNetCharacter.CleanLook(new GymNetLook { name = "a" }).username == string.Empty, "1-char name accepted");
        Require(GymNetCharacter.CleanLook("{not json") == null, "garbage look accepted");
    }

    private static void VerifyNames()
    {
        Require(PlayerAppearance.SanitizeName("  Big   Ron  ") == "Big Ron", "spaces not collapsed");
        Require(PlayerAppearance.SanitizeName("ab") == null, "short name accepted");
        Require(PlayerAppearance.SanitizeName(new string('Z', 30)).Length == PlayerAppearance.NameMax, "long name not capped");
        string line = PlayerAppearance.FillName("Welcome, {name}.");
        Require(line == "Welcome, champ." || (GymSessionService.Active != null && line.Contains(GymSessionService.Active.username)),
            "dialogue {name} not filled: " + line);
        Require(PlayerAppearance.FillName("No token") == "No token", "line without token changed");
    }
}
