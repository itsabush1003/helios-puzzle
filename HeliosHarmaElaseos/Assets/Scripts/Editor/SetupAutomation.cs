using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build.Reporting;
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

    private const string KeyPending   = "SetupAutomation.Pending";
    private const string KeyBatchMode = "SetupAutomation.BatchMode";
    private const string KeyRunBuild  = "SetupAutomation.RunBuild";
    private const string KeyOpenScene = "SetupAutomation.OpenScene";

    private const double ReloadWaitTimeoutSeconds = 10d;

    private static double _reloadWaitStartTime = 0.0d;

    // GUIメニューからの手動実行用エントリポイント
    [MenuItem("Tools/Setup Shader")]
    public static void SetupFromMenu()
    {
        ExecuteSetup(isBatchMode: false, force: false);
    }

    // コマンドライン（-executeMethod SetupAutomation.Run）からの自動実行用エントリポイント
    public static void Run()
    {
        bool force = HasCommandLineFlag("-force");
        if (!Application.isBatchMode) SessionState.SetBool(KeyOpenScene, true);
        ExecuteSetup(isBatchMode: Application.isBatchMode, force: force);
    }

    // CIからのビルド実行用エントリポイント
    public static void BuildWithSetup()
    {
        // アセットのセットアップ（失敗したら終了）
        ExecuteSetup(isBatchMode: Application.isBatchMode, force: false, runBuildFlag: true);
    }

    private static void RunBuild()
    {
        try
        {
            // ビルドターゲットと出力先を決定
            BuildTarget target = ResolveBuildTarget();
            string locationPath = target switch
            {
                BuildTarget.Android => "build/Android/App.apk",
                BuildTarget.iOS     => "build/iOS", // Xcodeプロジェクトの出力ディレクトリ
                _                   => "build/StandaloneWindows64/App.exe"
            };

            string outDir = target == BuildTarget.iOS
                ? locationPath
                : Path.GetDirectoryName(locationPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            // Build Settings で有効なシーンをビルド
            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            Debug.Log($"[Setup] ビルド開始: target={target}, output={locationPath}");

            BuildReport report = BuildPipeline.BuildPlayer(
                scenes,
                locationPath,
                target,
                BuildOptions.None
            );

            BuildSummary summary = report.summary;
            Debug.Log($"[Setup] ビルド結果: {summary.result} (errors: {summary.totalErrors}, time: {summary.totalTime})");

            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[Setup] ビルド処理中に予期しないエラーが発生しました:\n{ex.Message}");
            EditorApplication.Exit(1);
        }
    }

    private static void ExecuteSetup(bool isBatchMode, bool force, bool runBuildFlag = false)
    {
        try
        {
            // すでにセットアップ済みかチェック
            if (!force && IsAlreadySetup())
            {
                if (isBatchMode)
                {
                    Debug.Log("[Setup] すでにセットアップ済みのため処理をスキップします。（強制実行する場合は -force を指定してください）");
                    FinishSuccess(isBatchMode, runBuildFlag);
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
                    if (!overwrite)
                    {
                        FinishSuccess(isBatchMode, runBuildFlag);
                        return;
                    }
                }
            }

            ImportPackage(isBatchMode, runBuildFlag);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            HandleFailure($"予期しないエラーが発生しました:\n{ex.Message}", isBatchMode);
        }
    }

    private static bool ImportPackage(bool isBatchMode, bool runBuildFlag)
    {
        // 1. パッケージのパスを解決（引数優先 -> OS標準キャッシュから自動検索）
        string packagePath = ResolvePackagePath(TargetPackageKeyword);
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
                return false;
            }
        }

        // 2. パッケージインポート後に処理を継続できるよう状態を保存
        SessionState.SetBool(KeyPending, true);
        SessionState.SetBool(KeyBatchMode, isBatchMode);
        SessionState.SetBool(KeyRunBuild, runBuildFlag);

        UnsubscribeCallbacks();
        AssetDatabase.importPackageCompleted += OnImportCompleted;
        AssetDatabase.importPackageFailed    += OnImportFailed;
        AssetDatabase.importPackageCancelled += OnImportCancelled;

        // 3. パッケージをサイレントインポート
        Debug.Log($"[Setup] パッケージをインポート中: {packagePath}");
        AssetDatabase.ImportPackage(packagePath, false);

        return true;
    }

    private static bool ApplyShader(bool isBatchMode)
    {
        try
        {
            Debug.Log("[Setup] シェーダのカスタマイズを実行します");
            AssetDatabase.Refresh();
            Debug.Log("[Setup] AssetDabaseのリフレッシュを行いました");

            // 1. Shader Graph をコピー
            string copiedDir = Path.GetDirectoryName(CopiedShaderPath);
            if (!Directory.Exists(copiedDir)) Directory.CreateDirectory(copiedDir);

            if (File.Exists(CopiedShaderPath)) AssetDatabase.DeleteAsset(CopiedShaderPath);
            if (!AssetDatabase.CopyAsset(OriginalShaderPath, CopiedShaderPath))
            {
                HandleFailure($"Shader Graphのコピーに失敗しました: {OriginalShaderPath}", isBatchMode);
                return false;
            }

            // 2. Render Face を Back(1) に書き換え
            string shaderJson = File.ReadAllText(CopiedShaderPath);
            string updatedJson = Regex.Replace(shaderJson, "\"m_RenderFace\"\\s*:\\s*\\d+", "\"m_RenderFace\": 1");
            File.WriteAllText(CopiedShaderPath, updatedJson);

            // 3. 変更を反映させるため再インポート
            AssetDatabase.ImportAsset(CopiedShaderPath, ImportAssetOptions.ForceUpdate);
            Debug.Log($"[Setup] シェーダのカスタマイズを反映しました : {CopiedShaderPath}");

            // 4. マテリアルに新しいシェーダーを割り当て
            Shader backFaceShader = AssetDatabase.LoadAssetAtPath<Shader>(CopiedShaderPath);
            Material targetMat = AssetDatabase.LoadAssetAtPath<Material>(TargetMaterialPath);

            if (backFaceShader == null || targetMat == null)
            {
                HandleFailure("シェーダーまたはマテリアルのロードに失敗しました。", isBatchMode);
                return false;
            }

            targetMat.shader = backFaceShader;
            EditorUtility.SetDirty(targetMat);
            AssetDatabase.SaveAssets();
            Debug.Log("[Setup] AssetDatabaseにすべての変更を保存しました");

            return true;
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            HandleFailure($"予期しないエラーが発生しました:\n{ex.Message}", isBatchMode);
            return false;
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

    private static void FinishSuccess(bool isBatchMode, bool runBuild)
    {
        Debug.Log("[Setup] セットアップ処理が正常に完了しました。");

        if (runBuild)
        {
            RunBuild();
            return;
        }

        if (isBatchMode)
        {
            EditorApplication.Exit(0);
        }
        else
        {
            EditorUtility.DisplayDialog("セットアップ完了", "Shader Graphの複製・編集およびマテリアルへの適用が完了しました。", "OK");
            if (SessionState.GetBool(KeyOpenScene, false))
            {
                SessionState.EraseBool(KeyOpenScene);
                EditorSceneManager.OpenScene("Assets/Scenes/TitleScene.unity");
            }
        }
    }

    // ドメインリロード（パッケージ内スクリプトの再コンパイル）後の復帰用
    [InitializeOnLoadMethod]
    private static void ResumeAfterDomainReload()
    {
        if (!SessionState.GetBool(KeyPending, false)) return;
        Debug.Log("[Setup] Domain Reloadが発生しました。パッケージのインポートを待機します");

        // リロード後にコールバックが発火するケースに備えて再購読
        UnsubscribeCallbacks();
        AssetDatabase.importPackageCompleted += OnImportCompleted;
        AssetDatabase.importPackageFailed    += OnImportFailed;
        AssetDatabase.importPackageCancelled += OnImportCancelled;

        _reloadWaitStartTime = EditorApplication.timeSinceStartup;
        EditorApplication.update -= WaitForImportedShaderAfterReload;
        EditorApplication.update += WaitForImportedShaderAfterReload;
    }

    private static void WaitForImportedShaderAfterReload()
    {
        if (!SessionState.GetBool(KeyPending, false))
        {
            EditorApplication.update -= WaitForImportedShaderAfterReload;
            return;
        }

        if (File.Exists(OriginalShaderPath))
        {
            EditorApplication.update -= WaitForImportedShaderAfterReload;
            bool isBatchMode = SessionState.GetBool(KeyBatchMode, Application.isBatchMode);
            bool runBuild = SessionState.GetBool(KeyRunBuild, false);
            ClearPendingState();
            UnsubscribeCallbacks();
            if(ApplyShader(isBatchMode))
            {
                FinishSuccess(isBatchMode, runBuild);
            }
            return;
        }

        if (EditorApplication.timeSinceStartup - _reloadWaitStartTime >= ReloadWaitTimeoutSeconds)
        {
            EditorApplication.update -= WaitForImportedShaderAfterReload;
            bool isBatchMode = SessionState.GetBool(KeyBatchMode, Application.isBatchMode);
            ClearPendingState();
            UnsubscribeCallbacks();
            HandleFailure($"インポート後の待機がタイムアウトしました。対象ファイルが見つかりません: {OriginalShaderPath}", isBatchMode);
        }
    }

    private static void OnImportCompleted(string packageName)
    {
        if (!SessionState.GetBool(KeyPending, false)) return;
        Debug.Log($"[Setup] パッケージのインポートが完了しました： {packageName}");

        bool isBatchMode = SessionState.GetBool(KeyBatchMode, Application.isBatchMode);
        bool runBuild = SessionState.GetBool(KeyRunBuild, false);
        ClearPendingState();
        UnsubscribeCallbacks();

        // 念のため次フレームでファイル反映後に実行
        EditorApplication.delayCall += () => {
            if (!File.Exists(OriginalShaderPath))
            {
                HandleFailure(
                    $"インポートは完了しましたが、対象の Shader Graph が見つかりません（パス違いまたは別パッケージの可能性）: {OriginalShaderPath}, インポートされたパッケージ名 : {packageName}",
                    isBatchMode
                );
                return;
            }
            if (ApplyShader(isBatchMode))
            {
                FinishSuccess(isBatchMode, runBuild);
            }
        };
    }

    private static void OnImportFailed(string packageName, string errorMessage)
    {
        bool isBatchMode = SessionState.GetBool(KeyBatchMode, Application.isBatchMode);
        ClearPendingState();
        UnsubscribeCallbacks();
        HandleFailure($"パッケージのインポートに失敗しました ({packageName}): {errorMessage}", isBatchMode);
    }

    private static void OnImportCancelled(string packageName)
    {
        bool isBatchMode = SessionState.GetBool(KeyBatchMode, Application.isBatchMode);
        ClearPendingState();
        UnsubscribeCallbacks();
        HandleFailure($"パッケージのインポートがキャンセルされました ({packageName})", isBatchMode);
    }

    private static BuildTarget ResolveBuildTarget()
    {
        string targetPlatform = GetCommandLineArg("-targetPlatform");
        if (!string.IsNullOrEmpty(targetPlatform) && Enum.TryParse(targetPlatform, ignoreCase: true, out BuildTarget parsed))
        {
            return parsed;
        }
        return EditorUserBuildSettings.activeBuildTarget;
    }

    private static string ResolvePackagePath(string packageKeyword)
    {
        const string extension = ".unitypackage";
        string argPath = GetCommandLineArg("-packagePath");
        if (!string.IsNullOrEmpty(argPath))
        {
            if (File.Exists(argPath))
            {
                return argPath;
            }
            else if (File.Exists(Path.ChangeExtension(argPath, extension)))
            {
                return Path.ChangeExtension(argPath, extension);
            }
            else if (Directory.Exists(argPath))
            {
                string filePath = Path.ChangeExtension(Path.Combine(argPath, packageKeyword), extension);
                if (File.Exists(filePath))
                {
                    return filePath;
                }
            }
            else
            {
                Debug.LogWarning($"[Setup] 指定された '{argPath}' のunitypackageは見つかりませんでした\nキャッシュフォルダの検索に移行します");
            }
        }

        string cacheRoot = GetAssetStoreCacheDirectory();
        if (string.IsNullOrEmpty(cacheRoot) || !Directory.Exists(cacheRoot))
        {
            return null;
        }

        Debug.Log($"[Setup] キャッシュフォルダから検索中: {cacheRoot}");

        return Directory.EnumerateFiles(cacheRoot, "*.unitypackage", SearchOption.AllDirectories)
            .Where(path => Path.GetFileNameWithoutExtension(path)
                .IndexOf(packageKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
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

    private static void ClearPendingState()
    {
        SessionState.EraseBool(KeyPending);
        SessionState.EraseBool(KeyBatchMode);
        SessionState.EraseBool(KeyRunBuild);
    }

    private static void UnsubscribeCallbacks()
    {
        AssetDatabase.importPackageCompleted -= OnImportCompleted;
        AssetDatabase.importPackageFailed    -= OnImportFailed;
        AssetDatabase.importPackageCancelled -= OnImportCancelled;
    }
}
