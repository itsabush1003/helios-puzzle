using System;
using System.Reflection;
using HeliosHarmaElaseos.Controller;
using HeliosHarmaElaseos.Model;
using UnityEditor;
using UnityEngine;

namespace HeliosHarmaElaseos.Editor
{
    /// <summary>
    /// Editor window that visualizes the internal _cells state of GridData at runtime.
    /// Open via: Window > Helios Debug > Grid Data Visualizer
    /// </summary>
    public class GridDataDebugWindow : EditorWindow
    {
        // ---- Color config ----
        private static readonly Color ColorEmpty       = new Color(0.15f, 0.15f, 0.15f);
        private static readonly Color ColorPhotoSphere = new Color(0.25f, 0.55f, 1.00f);
        private static readonly Color ColorSunspot     = new Color(1.00f, 0.65f, 0.10f);
        private static readonly Color ColorSpecial     = new Color(0.60f, 0.20f, 1.00f);

        // ---- State ----
        private GridData     _gridData;
        private BlockType[,] _cells;      // snapshot
        private FieldInfo    _cellsField;

        private float  _cellSize           = 28f;
        private bool   _autoRefresh        = true;
        private double _lastRefreshAt      = 0;
        private float  _refreshIntervalSec = 0.1f;

        private Vector2 _scrollPos;
        private string  _statusMessage = "Press Refresh or enable Auto Refresh and enter Play Mode.";

        // ---- Menu ----
        [MenuItem("Window/Helios Debug/Grid Data Visualizer")]
        public static void OpenWindow()
        {
            var window = GetWindow<GridDataDebugWindow>("Grid Data Visualizer");
            window.minSize = new Vector2(300, 400);
            window.Show();
        }

        // ---- Lifecycle ----
        private void OnEnable()
        {
            _cellsField = typeof(GridData).GetField(
                "_cells",
                BindingFlags.NonPublic | BindingFlags.Instance);

            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                TryFetchGridData();
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
                _gridData      = null;
                _cells         = null;
                _statusMessage = "Exited Play Mode.";
                Repaint();
            }
        }

        private void Update()
        {
            if (!_autoRefresh || !Application.isPlaying) return;

            if (EditorApplication.timeSinceStartup - _lastRefreshAt >= _refreshIntervalSec)
            {
                if (_gridData == null) TryFetchGridData();
                else                  RefreshSnapshot();
                _lastRefreshAt = EditorApplication.timeSinceStartup;
                Repaint();
            }
        }

        // ---- Data fetch via Reflection ----
        private void TryFetchGridData()
        {
            var initializer = FindFirstObjectByType<GameInitializer>();
            if (initializer == null)
            {
                _statusMessage = "GameInitializer not found in scene.";
                return;
            }

            // Path 1: GameInitializer._manager -> TurnManager._gridData (GridData)
            var managerField = typeof(GameInitializer).GetField(
                "_manager",
                BindingFlags.NonPublic | BindingFlags.Instance);

            if (managerField != null)
            {
                var manager = managerField.GetValue(initializer);
                if (manager != null)
                {
                    // TurnManager._gridData is named "_gridData" and typed GridData
                    var gridDataField = manager.GetType().GetField(
                        "_gridData",
                        BindingFlags.NonPublic | BindingFlags.Instance);

                    if (gridDataField != null && gridDataField.FieldType == typeof(GridData))
                        _gridData = gridDataField.GetValue(manager) as GridData;

                    // Generic fallback: scan all fields for first GridData
                    if (_gridData == null)
                    {
                        foreach (var f in manager.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
                        {
                            if (f.FieldType == typeof(GridData))
                            {
                                _gridData = f.GetValue(manager) as GridData;
                                break;
                            }
                        }
                    }
                }
            }

            // Path 2: Fallback — GridView._grid (IReadOnlyGridData, may be a GridData)
            if (_gridData == null)
            {
                var gridView = FindFirstObjectByType<HeliosHarmaElaseos.View.GridView>();
                if (gridView != null)
                {
                    var gridField = typeof(HeliosHarmaElaseos.View.GridView).GetField(
                        "_grid",
                        BindingFlags.NonPublic | BindingFlags.Instance);

                    if (gridField != null)
                        _gridData = gridField.GetValue(gridView) as GridData;
                }
            }

            if (_gridData == null)
            {
                _statusMessage = "Could not locate GridData instance. Ensure the game is running.";
                return;
            }

            RefreshSnapshot();
            _statusMessage = $"Tracking GridData ({_gridData.Width}\u00d7{_gridData.Height})";
        }

        private void RefreshSnapshot()
        {
            if (_gridData == null || _cellsField == null) return;
            _cells = _cellsField.GetValue(_gridData) as BlockType[,];
        }

        // ---- GUI ----
        private void OnGUI()
        {
            DrawToolbar();
            EditorGUILayout.Space(4);

            if (_cells == null)
            {
                EditorGUILayout.HelpBox(_statusMessage, MessageType.Info);
                return;
            }

            DrawLegend();
            EditorGUILayout.Space(4);
            DrawStats();
            EditorGUILayout.Space(6);

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);
            DrawGrid();
            EditorGUILayout.EndScrollView();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(70)))
            {
                TryFetchGridData();
                Repaint();
            }

            _autoRefresh = GUILayout.Toggle(_autoRefresh, "Auto", EditorStyles.toolbarButton, GUILayout.Width(50));

            GUILayout.Label("Interval:", EditorStyles.largeLabel, GUILayout.Width(52));
            _refreshIntervalSec = EditorGUILayout.Slider(_refreshIntervalSec, 0.05f, 2f, GUILayout.Width(140));

            GUILayout.Label("Cell px:", EditorStyles.largeLabel, GUILayout.Width(50));
            _cellSize = EditorGUILayout.Slider(_cellSize, 14f, 60f, GUILayout.Width(130));

            GUILayout.FlexibleSpace();
            GUILayout.Label(_statusMessage, EditorStyles.largeLabel);

            EditorGUILayout.EndHorizontal();
        }

        private void DrawLegend()
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Legend:", GUILayout.Width(50));
            DrawLegendEntry("Empty",       ColorEmpty);
            DrawLegendEntry("PhotoSphere", ColorPhotoSphere);
            DrawLegendEntry("Sunspot",     ColorSunspot);
            DrawLegendEntry("Special",     ColorSpecial);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawLegendEntry(string label, Color color)
        {
            var savedColor = GUI.backgroundColor;
            GUI.backgroundColor = color;
            GUILayout.Box("  ", GUILayout.Width(18), GUILayout.Height(18));
            GUI.backgroundColor = savedColor;
            GUILayout.Label(label, GUILayout.Width(84));
        }

        private void DrawStats()
        {
            if (_cells == null) return;

            int rows = _cells.GetLength(0);
            int cols = _cells.GetLength(1);

            int countEmpty = 0, countPhoto = 0, countSun = 0, countSpecial = 0;
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                switch (_cells[y, x])
                {
                    case BlockType.Empty:       countEmpty++;   break;
                    case BlockType.PhotoSphere: countPhoto++;   break;
                    case BlockType.Sunspot:     countSun++;     break;
                    case BlockType.Special:     countSpecial++; break;
                }
            }

            EditorGUILayout.LabelField(
                $"Grid: {cols}x{rows}  |  " +
                $"Empty:{countEmpty}  PhotoSphere:{countPhoto}  Sunspot:{countSun}  Special:{countSpecial}",
                EditorStyles.miniLabel);
        }

        private void DrawGrid()
        {
            if (_cells == null) return;

            int rows = _cells.GetLength(0); // Height (y)
            int cols = _cells.GetLength(1); // Width  (x)

            float cs = _cellSize;

            // Column index header
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(32); // row label gutter
            for (int x = 0; x < cols; x++)
                GUILayout.Label(x.ToString(), GetCenteredMiniLabel(), GUILayout.Width(cs));
            EditorGUILayout.EndHorizontal();

            for (int y = rows - 1; y >= 0; y--)
            {
                EditorGUILayout.BeginHorizontal();

                // Row index label
                GUILayout.Label(y.ToString(), GetCenteredMiniLabel(), GUILayout.Width(28));

                for (int x = 0; x < cols; x++)
                    DrawCell(_cells[y, x], cs);

                EditorGUILayout.EndHorizontal();
            }
        }

        private static void DrawCell(BlockType bt, float size)
        {
            var savedColor = GUI.backgroundColor;
            GUI.backgroundColor = BlockTypeToColor(bt);
            GUILayout.Box(BlockTypeToShortLabel(bt), GetCellStyle(), GUILayout.Width(size), GUILayout.Height(size));
            GUI.backgroundColor = savedColor;
        }

        private static Color BlockTypeToColor(BlockType bt) => bt switch
        {
            BlockType.Empty       => ColorEmpty,
            BlockType.PhotoSphere => ColorPhotoSphere,
            BlockType.Sunspot     => ColorSunspot,
            BlockType.Special     => ColorSpecial,
            _                     => Color.magenta
        };

        private static string BlockTypeToShortLabel(BlockType bt) => bt switch
        {
            BlockType.Empty       => "",
            BlockType.PhotoSphere => "P",
            BlockType.Sunspot     => "S",
            BlockType.Special     => "X",
            _                     => "?"
        };

        // ---- Cached GUIStyles ----
        private static GUIStyle _cellStyle;
        private static GUIStyle GetCellStyle()
        {
            if (_cellStyle != null) return _cellStyle;
            _cellStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize  = 9,
                fontStyle = FontStyle.Bold,
                padding   = new RectOffset(0, 0, 0, 0),
            };
            _cellStyle.normal.textColor = Color.white;
            return _cellStyle;
        }

        private static GUIStyle _centeredMiniLabel;
        private static GUIStyle GetCenteredMiniLabel()
        {
            if (_centeredMiniLabel != null) return _centeredMiniLabel;
            _centeredMiniLabel = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
            };
            return _centeredMiniLabel;
        }
    }
}
