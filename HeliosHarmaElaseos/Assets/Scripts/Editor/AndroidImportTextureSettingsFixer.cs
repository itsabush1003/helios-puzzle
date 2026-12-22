using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class AndroidImportTextureSettingsFixer
{
    private const string DefaultTargetFolder = "Assets/Fast_Mobile_Star/Textures";

    [MenuItem("Tools/Fix Android Import Texture Settings")]
    public static void FixFromMenu()
    {
        string targetFolder = EditorUtility.OpenFolderPanel("Select fix target floder", "Assets", DefaultTargetFolder);
        if (!string.IsNullOrEmpty(targetFolder))
        {
            FixFolder(Path.GetRelativePath(Directory.GetCurrentDirectory(), targetFolder));
        }
    }

    public static void FixFolder(string folderPath)
    {
        if (!AssetDatabase.IsValidFolder(folderPath))
        {
            Debug.LogWarning($"[AndroidSettingFixer] Target folder not found: {folderPath}");
            return;
        }

        string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { folderPath });
        int updatedCount = 0;

        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is not TextureImporter importer)
                {
                    continue;
                }

                if (ApplyFix(importer))
                {
                    importer.SaveAndReimport();
                    updatedCount++;
                }
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }

        Debug.Log($"[AndroidSettingFixer] Updated {updatedCount} texture(s) under {folderPath}.");
    }

    public static bool ApplyFix(TextureImporter importer)
    {
        bool changed = false;

        TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
        bool needsAndroidUpdate =
            android.overridden && (
            android.format == TextureImporterFormat.EAC_R ||
            android.format == TextureImporterFormat.EAC_R_SIGNED ||
            android.format == TextureImporterFormat.R8 ||
            android.format == TextureImporterFormat.R16 ||
            android.format == TextureImporterFormat.RFloat
            );

        if (needsAndroidUpdate)
        {
            android.name = "Android";
            android.format = TextureImporterFormat.ETC2_RGB4;
            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            android.maxTextureSize = Mathf.Max(width, height);
            importer.SetPlatformTextureSettings(android);
            changed = true;
        }

        return changed;
    }
}

public sealed class AndroidImportedTexturePostprocessor : AssetPostprocessor
{
    private const string TargetPrefix = "Assets/Fast_Mobile_Star/Textures";

    private void OnPreprocessTexture()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            return;
        }
        if (!assetPath.StartsWith(TargetPrefix))
        {
            return;
        }

        try
        {
            TextureImporter importer = (TextureImporter)assetImporter;
            if(AndroidImportTextureSettingsFixer.ApplyFix(importer))
            {
                Debug.Log($"[AndroidSettingFixer] Change import settings : {assetPath}");
            }
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Debug.LogError($"[AndroidSettingFixer] 予期しないエラーが発生しました:\n{ex.Message}");
        }
    }
}