using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class SetupAutomation
{
    // 検索する .unitypackage のファイル名（部分一致・大文字小文字を区別しない）
    private const string TargetPackageKeyword = "Fast Mobile Sun";

    // アセットパス設定
    private const string OriginalShaderPath = "Assets/Fast_Mobile_Star/Shaders/SunCore.shadergraph";
    private const string CopiedShaderPath   = "Assets/Shaders/CustomizedSunCore.shadergraph";
    private const string TargetMaterialPath = "Assets/Materials/m_customSunCore.mat";

    // GUIメニューからの手動実行用エントリポイント
    [MenuItem("Tools/Setup Shader")]
    public static void RunFromMenu()
    {
        ExecuteSetup(isBatchMode: false, force: false);
    }

    // コマンドライン（-executeMethod SetupAutomation.Run）からの自動実行用エントリポイント
    public static void Run()
    {
        bool force = HasCommandLineFlag("-force");
        ExecuteSetup(isBatchMode: Application.isBatchMode, force: force);
        EditorSceneManager.OpenScene("Assets/Scenes/TitleScene.unity");
    }

    private static void ExecuteSetup(bool isBatchMode, bool force)
    {
        try
        {
            // 0. すでにセットアップ済みかチェック
            if (!force && IsAlreadySetup())
            {
                if (isBatchMode)
                {
                    Debug.Log("[Setup] すでにセットアップ済みのため処理をスキップします。（強制実行する場合は -force を指定してください）");
                    EditorApplication.Exit(0);
                    return;
                }
                else
                {
                    bool overwrite = EditorUtility.DisplayDialog(
                        "セットアップ済み",
                        "すでにシェーダーの作成とマテリアルへの適用が完了しています。\nパッケージの再インポートからやり直しますか？",
                        "再実行する",
                        "キャンセル"
                    );
                    if (!overwrite) return;
                }
            }

            // 1. パッケージのパスを解決（引数優先 -> OS標準キャッシュから自動検索）
            string packagePath = ResolvePackagePath();
            if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
            {
                if (!isBatchMode)
                {
                    bool openDialog = EditorUtility.DisplayDialog(
                        "アセットが見つかりません",
                        $"キャッシュフォルダ内に '{TargetPackageKeyword}' を含む .unitypackage が見つかりませんでした。\n手動でファイルを選択しますか？",
                        "ファイルを選択",
                        "キャンセル"
                    );

                    if (openDialog)
                    {
                        packagePath = EditorUtility.OpenFilePanel("Select .unitypackage", "", "unitypackage");
                    }
                }

                if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
                {
                    HandleFailure(
                        $"'{TargetPackageKeyword}' を含む .unitypackage が見つかりませんでした。\nPackage Managerからダウンロード済みか確認してください。",
                        isBatchMode
                    );
                    return;
                }
            }

            // 2. パッケージをサイレントインポート
            Debug.Log($"[Setup] パッケージをインポート中: {packagePath}");
            AssetDatabase.ImportPackage(packagePath, false);
            AssetDatabase.Refresh();

            // 3. Shader Graph をコピー
            string copiedDir = Path.GetDirectoryName(CopiedShaderPath);
            if (!Directory.Exists(copiedDir)) Directory.CreateDirectory(copiedDir);

            if (File.Exists(CopiedShaderPath)) AssetDatabase.DeleteAsset(CopiedShaderPath);
            if (!AssetDatabase.CopyAsset(OriginalShaderPath, CopiedShaderPath))
            {
                HandleFailure($"Shader Graphのコピーに失敗しました: {OriginalShaderPath}", isBatchMode);
                return;
            }

            // 4. Render Face を Back(1) に書き換え
            string shaderJson = File.ReadAllText(CopiedShaderPath);
            string updatedJson = Regex.Replace(shaderJson, "\"m_RenderFace\"\\s*:\\s*\\d+", "\"m_RenderFace\": 1");
            File.WriteAllText(CopiedShaderPath, updatedJson);

            // 5. 変更を反映させるため再インポート
            AssetDatabase.ImportAsset(CopiedShaderPath, ImportAssetOptions.ForceUpdate);

            // 6. マテリアルに新しいシェーダーを割り当て
            Shader backFaceShader = AssetDatabase.LoadAssetAtPath<Shader>(CopiedShaderPath);
            Material targetMat = AssetDatabase.LoadAssetAtPath<Material>(TargetMaterialPath);

            if (backFaceShader == null || targetMat == null)
            {
                HandleFailure("シェーダーまたはマテリアルのロードに失敗しました。", isBatchMode);
                return;
            }

            targetMat.shader = backFaceShader;
            EditorUtility.SetDirty(targetMat);
            AssetDatabase.SaveAssets();

            // 7. 完了通知
            Debug.Log("[Setup] すべての処理が正常に完了しました。");
            if (isBatchMode)
            {
                EditorApplication.Exit(0);
            }
            else
            {
                EditorUtility.DisplayDialog("セットアップ完了", "Shader Graphの複製・編集およびマテリアルへの適用が完了しました。", "OK");
            }
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            HandleFailure($"予期しないエラーが発生しました:\n{ex.Message}", isBatchMode);
        }
    }

    private static bool IsAlreadySetup()
    {
        // コピー先シェーダーと対象マテリアルが両方ロードでき、かつ正しく割り当てられているか確認
        Shader customShader = AssetDatabase.LoadAssetAtPath<Shader>(CopiedShaderPath);
        Material targetMat = AssetDatabase.LoadAssetAtPath<Material>(TargetMaterialPath);

        if (customShader == null || targetMat == null)
        {
            return false;
        }

        return targetMat.shader == customShader;
    }

    private static void HandleFailure(string errorMessage, bool isBatchMode)
    {
        Debug.LogError($"[Setup] {errorMessage}");
        if (isBatchMode)
        {
            EditorApplication.Exit(1);
        }
        else
        {
            EditorUtility.DisplayDialog("セットアップ失敗", errorMessage, "OK");
        }
    }

    private static string ResolvePackagePath()
    {
        string argPath = GetCommandLineArg("-packagePath");
        if (!string.IsNullOrEmpty(argPath))
        {
            return argPath;
        }

        string cacheRoot = GetAssetStoreCacheDirectory();
        if (string.IsNullOrEmpty(cacheRoot) || !Directory.Exists(cacheRoot))
        {
            return null;
        }

        Debug.Log($"[Setup] キャッシュフォルダから検索中: {cacheRoot}");

        return Directory.EnumerateFiles(cacheRoot, "*.unitypackage", SearchOption.AllDirectories)
            .Where(path => Path.GetFileNameWithoutExtension(path)
                .IndexOf(TargetPackageKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string GetAssetStoreCacheDirectory()
    {
        if (Application.platform == RuntimePlatform.WindowsEditor)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "Unity", "Asset Store-5.x");
        }
        if (Application.platform == RuntimePlatform.OSXEditor)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            return Path.Combine(home, "Library", "Unity", "Asset Store-5.x");
        }
        if (Application.platform == RuntimePlatform.LinuxEditor)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            return Path.Combine(home, ".local", "share", "unity3d", "Asset Store-5.x");
        }
        return null;
    }

    private static string GetCommandLineArg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name) return args[i + 1];
        }
        return null;
    }

    private static bool HasCommandLineFlag(string flag)
    {
        return Environment.GetCommandLineArgs().Contains(flag);
    }
}
