// AIABuild.cs - builds the AI Apocalypse (AIA) paint-data catalog for DoW4 (Unity 6000.3.23f1, Addressables 2.9.1).
// Batch: Unity.exe -batchmode -quit -buildTarget Win64 -projectPath <this project> -executeMethod AIABuild.BuildAll
//        -logFile <log> [-aiaStaging <dir>] [-aiaOut <dir>]
// Staging layout (tools\titan_apdata.py): <staging>\<titan>\<material>\APid.png, APmaskA.png, APnuv.png
// Output: catalog_aia.bin/.hash + bundles + aia_apdata_manifest.tsv (titan/material -> asset GUID) in <aiaOut>.
using System;
using System.Collections.Generic;
using System.IO;
using KingArt.Dow.ArmyPainter;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using UnityEngine.AddressableAssets;

public static class AIABuild
{
    const string LibraryGuid = "0738efbea3304384d95693ed9644a25e";   // the game's ArmyPainterResourceLibrary
    // God Machines' shared region table (all 9 Warlord parts carry this exact list)
    static readonly int[] Lookup = {
        0x607fffff, 0, 0, 0x60280007, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x40000000, 0x40002081,
        0x607fbfff, 0x603002e3, 0, 0x60000006, 0x20000000, 0x6071a3e1, 0x4040a261, 0x605797fd,
        0x6077dfff, 0x60760267, 0, 0, 0x40020200, 0x603e021f, 0x40000000, 0 };
    const string AssetRoot = "Assets/AIA/Titans";
    const string GroupName = "AIA_Titans";
    static readonly string[] Maps = { "APid", "APmaskA", "APnuv" };

    static string Arg(string name, string fallback)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : fallback;
    }

    [MenuItem("AIA/Build paint catalog")]
    public static void BuildAll()
    {
        string staging = Arg("-aiaStaging", Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Staging", "apdata")));
        string outDir = Arg("-aiaOut", Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Staging", "aia_catalog")));
        Debug.Log($"[AIA] staging {staging} -> {outDir}");

        var made = ImportStaging(staging);
        if (made.Count == 0) throw new Exception("[AIA] nothing in staging");
        string audioStaging = Arg("-aiaAudio", Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Staging", "audio")));
        var clips = ImportAudio(audioStaging);

        var settings = SetupAddressables();
        var group = settings.FindGroup(GroupName) ?? CreateGroup(settings);
        var manifest = new List<string> { "# titan/material\tasset GUID\taddress" };
        foreach (var kv in made)
        {
            string guid = AssetDatabase.AssetPathToGUID(kv.Value);
            var entry = settings.CreateOrMoveEntry(guid, group, false, false);
            entry.address = "AIA/titans/" + kv.Key + "/apdata";
            manifest.Add($"{kv.Key}\t{guid}\t{entry.address}");
        }
        // 12-10: Titan sounds (Adeptus Titanicus: Dominus clips, tools\titan_audio.py) as AudioClips in the same catalog
        var audioManifest = new List<string> { "# clip name\tasset GUID\taddress" };
        foreach (var kv in clips)
        {
            string guid = AssetDatabase.AssetPathToGUID(kv.Value);
            var entry = settings.CreateOrMoveEntry(guid, group, false, false);
            entry.address = "AIA/audio/" + kv.Key;
            audioManifest.Add($"{kv.Key}\t{guid}\t{entry.address}");
        }
        settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
        AssetDatabase.SaveAssets();

        AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult result);
        if (!string.IsNullOrEmpty(result.Error)) throw new Exception("[AIA] Addressables build failed: " + result.Error);

        string built = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "AIABuild",
            EditorUserBuildSettings.activeBuildTarget.ToString()));
        Directory.CreateDirectory(outDir);
        foreach (var f in Directory.GetFiles(built))
            File.Copy(f, Path.Combine(outDir, Path.GetFileName(f)), true);
        File.WriteAllLines(Path.Combine(outDir, "aia_apdata_manifest.tsv"), manifest);
        File.WriteAllLines(Path.Combine(outDir, "aia_audio_manifest.tsv"), audioManifest);
        string roles = Path.Combine(audioStaging, "aia_titan_sounds.json");
        if (File.Exists(roles)) File.Copy(roles, Path.Combine(outDir, "aia_titan_sounds.json"), true);
        Debug.Log($"[AIA] build done: {made.Count} paint-data assets, {clips.Count} audio clips, files from {built} copied to {outDir}");
    }

    // Titan sound clips: forced to mono (3D placement), Vorbis in memory, loaded in the background
    static Dictionary<string, string> ImportAudio(string staging)
    {
        var made = new Dictionary<string, string>();
        if (!Directory.Exists(staging)) return made;
        const string dst = "Assets/AIA/Audio";
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(staging, "*.ogg"))
            File.Copy(f, $"{dst}/{Path.GetFileName(f)}", true);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (var f in Directory.GetFiles(staging, "*.ogg"))
        {
            string name = Path.GetFileNameWithoutExtension(f), path = $"{dst}/{Path.GetFileName(f)}";
            var ai = (AudioImporter)AssetImporter.GetAtPath(path);
            if (ai == null) throw new Exception("[AIA] audio did not import: " + path);
            ai.forceToMono = true;
            ai.loadInBackground = true;
            var s = ai.defaultSampleSettings;
            s.loadType = AudioClipLoadType.CompressedInMemory;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.7f;
            s.preloadAudioData = true;
            ai.defaultSampleSettings = s;
            ai.SaveAndReimport();
            made[name] = path;
        }
        return made;
    }

    static Dictionary<string, string> ImportStaging(string staging)
    {
        var jobs = new List<(string titan, string mat, string src, string dst)>();
        foreach (var titanDir in Directory.GetDirectories(staging))
            foreach (var matDir in Directory.GetDirectories(titanDir))
            {
                string titan = Path.GetFileName(titanDir), mat = Path.GetFileName(matDir);
                if (!File.Exists(Path.Combine(matDir, "APid.png"))) continue;
                jobs.Add((titan, mat, matDir, $"{AssetRoot}/{titan}/{mat}"));
            }
        foreach (var j in jobs)
        {
            Directory.CreateDirectory(j.dst);
            foreach (var n in Maps)
                File.Copy(Path.Combine(j.src, n + ".png"), $"{j.dst}/aia_{j.titan}_{j.mat}_{n}.png", true);
        }
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var made = new Dictionary<string, string>();
        foreach (var j in jobs)
        {
            var tex = new Dictionary<string, Texture2D>();
            foreach (var n in Maps)
            {
                string p = $"{j.dst}/aia_{j.titan}_{j.mat}_{n}.png";
                SetupPaintTexture(p);
                tex[n] = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                if (tex[n] == null) throw new Exception("[AIA] texture did not import: " + p);
            }
            string ap = $"{j.dst}/aia_{j.titan}_{j.mat}_apdata.asset";
            var d = AssetDatabase.LoadAssetAtPath<ArmyPainterModelData>(ap);
            if (d == null)
            {
                d = ScriptableObject.CreateInstance<ArmyPainterModelData>();
                AssetDatabase.CreateAsset(d, ap);
            }
            d._regionMaskTexture = tex["APid"];
            d._effectMaskTexture = tex["APmaskA"];
            d._meshDataTexture = tex["APnuv"];
            d._regionMaskLookup = (int[])Lookup.Clone();
            d._library = new AssetReferenceT<ArmyPainterResourceLibrary>(LibraryGuid);
            d._mipmaps = false;
            d._compression = true;
            d._culling = 64;
            d._material = null;   // filled at runtime by the AIA helpers (copy of the game's unit material + our maps)
            d._mesh = null;       // filled at runtime by the AIA helpers (the ModKit hull mesh)
            EditorUtility.SetDirty(d);
            made[$"{j.titan}/{j.mat}"] = ap;
        }
        AssetDatabase.SaveAssets();
        return made;
    }

    // God Machines' settings for all three paint maps: BC7, one mip, point filter, linear, not readable.
    static void SetupPaintTexture(string path)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = false;
        ti.mipmapEnabled = false;
        ti.filterMode = FilterMode.Point;
        ti.wrapMode = TextureWrapMode.Repeat;
        ti.isReadable = false;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.alphaSource = TextureImporterAlphaSource.FromInput;
        ti.alphaIsTransparency = false;
        ti.maxTextureSize = 4096;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        var ps = ti.GetPlatformTextureSettings("Standalone");
        ps.overridden = true;
        ps.format = TextureImporterFormat.BC7;
        ps.maxTextureSize = 4096;
        ps.compressionQuality = 100;
        ti.SetPlatformTextureSettings(ps);
        ti.SaveAndReimport();
    }

    // Packs are built like the game's own: a "remote" catalog named catalog_<version>.bin next to its bundles.
    // Load path {AIA.Root} is filled at runtime by the helpers (AddressablesRuntimeProperties.SetPropertyValue).
    static AddressableAssetSettings SetupAddressables()
    {
        var s = AddressableAssetSettingsDefaultObject.GetSettings(true);
        string profile = s.activeProfileId;
        s.profileSettings.SetValue(profile, AddressableAssetSettings.kRemoteBuildPath, "AIABuild/[BuildTarget]");
        s.profileSettings.SetValue(profile, AddressableAssetSettings.kRemoteLoadPath, "{AIA.Root}");
        s.OverridePlayerVersion = "aia";
        s.BuildRemoteCatalog = true;
        s.RemoteCatalogBuildPath.SetVariableByName(s, AddressableAssetSettings.kRemoteBuildPath);
        s.RemoteCatalogLoadPath.SetVariableByName(s, AddressableAssetSettings.kRemoteLoadPath);
        // The script entries (MonoScripts) go into their own "monoscripts" bundle, built with the DEFAULT group's paths. Build 1
        // (12-09) left it in Library with a StreamingAssets load path the game would never find. God Machines ships its monoscripts
        // bundle next to its catalog: the default group gets our paths too, so ours lands in AIABuild and loads from {AIA.Root}.
        var dg = s.DefaultGroup != null ? s.DefaultGroup.GetSchema<BundledAssetGroupSchema>() : null;
        if (dg == null) throw new Exception("[AIA] default group has no bundled schema");
        dg.BuildPath.SetVariableByName(s, AddressableAssetSettings.kRemoteBuildPath);
        dg.LoadPath.SetVariableByName(s, AddressableAssetSettings.kRemoteLoadPath);
        EditorUtility.SetDirty(dg);
        EditorUtility.SetDirty(s);
        return s;
    }

    static AddressableAssetGroup CreateGroup(AddressableAssetSettings s)
    {
        var g = s.CreateGroup(GroupName, false, false, true, null,
            typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
        var b = g.GetSchema<BundledAssetGroupSchema>();
        b.BuildPath.SetVariableByName(s, AddressableAssetSettings.kRemoteBuildPath);
        b.LoadPath.SetVariableByName(s, AddressableAssetSettings.kRemoteLoadPath);
        b.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogether;
        b.BundleNaming = BundledAssetGroupSchema.BundleNamingStyle.NoHash;
        b.Compression = BundledAssetGroupSchema.BundleCompressionMode.LZ4;
        b.IncludeGUIDInCatalog = true;
        b.IncludeAddressInCatalog = true;
        b.IncludeLabelsInCatalog = false;
        b.UseAssetBundleCrc = false;
        return g;
    }
}
