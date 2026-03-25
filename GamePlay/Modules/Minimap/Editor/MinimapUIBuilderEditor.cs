using System.IO;
using Minimap.Core;
using Minimap.Extras;
using Minimap.Interaction;
using Minimap.Markers;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Minimap.Editor
{
    /// <summary>
    /// 小地图UI编辑器生成工具
    /// 职责：
    /// 1. 一键生成默认可运行的小地图UI结构
    /// 2. 自动创建测试资源并完成核心字段回填
    /// 3. 自动创建带前向指示的测试玩家，降低模式2旋转观感误判
    /// 设计意图：
    /// - 我把结构搭建、字段绑定、测试资源准备合并成一次编辑器操作，避免手工接线导致的高频失误
    /// - 我显式把自动生成资源限制在固定目录，防止工具生成物污染业务资源目录
    /// - 我把“朝向表达”直接纳入测试资源生成，避免模式2调试被低辨识度素材干扰
    /// </summary>
    public static class MinimapUIBuilderEditor
    {
        private const string CreateMenuPath =
            "Tools/GamePlay/Minimap/Create Default Minimap UI (Ready To Test)";

        private const string DeleteGeneratedMenuPath =
            "Tools/GamePlay/Minimap/Delete Generated Test Assets";

        private const string GeneratedRootFolder = "Assets/GamePlay/Modules/Minimap/Generated";
        private const string GeneratedConfigPath = GeneratedRootFolder + "/AutoTest_MapConfig.asset";
        private const string GeneratedMarkerPrefabPath = GeneratedRootFolder + "/AutoTest_DefaultMarker.prefab";
        private const string GeneratedQuestMarkerPrefabPath = GeneratedRootFolder + "/AutoTest_QuestMarker.prefab";
        private const string GeneratedBgTexturePath = GeneratedRootFolder + "/AutoTest_MinimapBg.png";

        private const string RootName = "Minimap Root";
        private const string MaskViewName = "Mask View";
        private const string MapPivotName = "Map Pivot";
        private const string ContentRootName = "Content Root";
        private const string MapImageName = "Map Image";
        private const string RouteLineName = "Route Line";
        private const string MarkersContainerName = "Markers Container";
        private const string ControlsName = "Controls";
        private const string BtnZoomInName = "Btn Zoom In";
        private const string BtnZoomOutName = "Btn Zoom Out";
        private const string BtnLocateName = "Btn Locate";
        private const string TestPlayerName = "Minimap Test Player";
        private const string TestPlayerForwardName = "Forward Arrow";

        private const float DefaultMapSize = 512f;
        private const int BgTextureSize = 256;

        [MenuItem(CreateMenuPath, priority = 1001)]
        public static void CreateDefaultMinimapUIReadyToTest()
        {
            EnsureGeneratedFolders();

            Canvas canvas = GetOrCreateCanvas();
            if (canvas == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 生成失败: 无法创建或获取 Canvas");
                return;
            }

            EnsureEventSystem();

            Transform existingRoot = canvas.transform.Find(RootName);
            if (existingRoot != null)
            {
                Selection.activeGameObject = existingRoot.gameObject;
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 生成终止: Canvas {canvas.name} 下已存在同名节点 {RootName}，当前对象={existingRoot.name}");
                return;
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Create Default Minimap UI Ready To Test");

            MapConfig generatedConfig = GetOrCreateMapConfig();
            if (generatedConfig == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 生成失败: 测试 MapConfig 创建失败");
                return;
            }

            Sprite generatedBgSprite = GetOrCreateBackgroundSprite();
            if (generatedBgSprite == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 生成失败: 测试底图 Sprite 创建失败");
                return;
            }

            MapMarker defaultMarkerPrefab = GetOrCreateDefaultMarkerPrefab();
            if (defaultMarkerPrefab == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 生成失败: 默认 Marker Prefab 创建失败");
                return;
            }

            MapMarker questMarkerPrefab = GetOrCreateQuestMarkerPrefab();
            if (questMarkerPrefab == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 生成失败: 任务 Marker Prefab 创建失败");
                return;
            }

            GameObject root = CreateUIObject(RootName, canvas.transform);
            if (root == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 根节点 {RootName} 创建失败");
                return;
            }

            RectTransform rootRt = GetRectTransform(root);
            Image rootImage = AddOrGetComponent<Image>(root);
            MinimapManager manager = AddOrGetComponent<MinimapManager>(root);
            QuestNavigator questNavigator = AddOrGetComponent<QuestNavigator>(root);

            if (rootRt == null || rootImage == null || manager == null || questNavigator == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 生成失败: 根节点组件不完整，root={root.name}, rootRt={rootRt}, rootImage={rootImage}, manager={manager}, questNavigator={questNavigator}");
                return;
            }

            ConfigureRoot(rootRt, rootImage);

            GameObject maskView = CreateUIObject(MaskViewName, root.transform);
            if (maskView == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {MaskViewName} 创建失败");
                return;
            }

            RectTransform maskRt = GetRectTransform(maskView);
            Image maskImage = AddOrGetComponent<Image>(maskView);
            Mask mask = AddOrGetComponent<Mask>(maskView);
            MinimapInteraction interaction = AddOrGetComponent<MinimapInteraction>(maskView);

            if (maskRt == null || maskImage == null || mask == null || interaction == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 生成失败: Mask View 组件不完整，maskRt={maskRt}, maskImage={maskImage}, mask={mask}, interaction={interaction}");
                return;
            }

            ConfigureMaskView(maskRt, maskImage, mask);

            GameObject mapPivot = CreateUIObject(MapPivotName, maskView.transform);
            if (mapPivot == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {MapPivotName} 创建失败");
                return;
            }

            RectTransform mapPivotRt = GetRectTransform(mapPivot);
            if (mapPivotRt == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {MapPivotName} 缺失 RectTransform");
                return;
            }

            ConfigureCenteredRect(mapPivotRt, DefaultMapSize, DefaultMapSize);

            GameObject contentRoot = CreateUIObject(ContentRootName, mapPivot.transform);
            if (contentRoot == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {ContentRootName} 创建失败");
                return;
            }

            RectTransform contentRootRt = GetRectTransform(contentRoot);
            if (contentRootRt == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {ContentRootName} 缺失 RectTransform");
                return;
            }

            ConfigureCenteredRect(contentRootRt, DefaultMapSize, DefaultMapSize);

            GameObject mapImage = CreateUIObject(MapImageName, contentRoot.transform);
            if (mapImage == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {MapImageName} 创建失败");
                return;
            }

            RectTransform mapImageRt = GetRectTransform(mapImage);
            Image mapBgImage = AddOrGetComponent<Image>(mapImage);
            if (mapImageRt == null || mapBgImage == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 生成失败: Map Image 组件不完整，mapImageRt={mapImageRt}, mapBgImage={mapBgImage}");
                return;
            }

            ConfigureCenteredRect(mapImageRt, DefaultMapSize, DefaultMapSize);
            ConfigureMapImage(mapBgImage);
            mapBgImage.sprite = generatedBgSprite;

            GameObject routeLine = CreateUIObject(RouteLineName, contentRoot.transform);
            if (routeLine == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {RouteLineName} 创建失败");
                return;
            }

            RectTransform routeRt = GetRectTransform(routeLine);
            UIMapLineRenderer lineRenderer = AddOrGetComponent<UIMapLineRenderer>(routeLine);
            MinimapRouteManager routeManager = AddOrGetComponent<MinimapRouteManager>(routeLine);

            if (routeRt == null || lineRenderer == null || routeManager == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 生成失败: Route Line 组件不完整，routeRt={routeRt}, lineRenderer={lineRenderer}, routeManager={routeManager}");
                return;
            }

            ConfigureCenteredRect(routeRt, DefaultMapSize, DefaultMapSize);
            ConfigureRouteRenderer(lineRenderer);

            GameObject markersContainer = CreateUIObject(MarkersContainerName, contentRoot.transform);
            if (markersContainer == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {MarkersContainerName} 创建失败");
                return;
            }

            RectTransform markersRt = GetRectTransform(markersContainer);
            if (markersRt == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {MarkersContainerName} 缺失 RectTransform");
                return;
            }

            ConfigureCenteredRect(markersRt, DefaultMapSize, DefaultMapSize);

            GameObject controls = CreateUIObject(ControlsName, root.transform);
            if (controls == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {ControlsName} 创建失败");
                return;
            }

            RectTransform controlsRt = GetRectTransform(controls);
            if (controlsRt == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 生成失败: 节点 {ControlsName} 缺失 RectTransform");
                return;
            }

            ConfigureControlsRoot(controlsRt);

            GameObject btnZoomIn = CreateButton(controls.transform, BtnZoomInName, "+");
            GameObject btnZoomOut = CreateButton(controls.transform, BtnZoomOutName, "-");
            GameObject btnLocate = CreateButton(controls.transform, BtnLocateName, "Locate");

            if (btnZoomIn == null || btnZoomOut == null || btnLocate == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 生成失败: 控制按钮创建失败，btnZoomIn={btnZoomIn}, btnZoomOut={btnZoomOut}, btnLocate={btnLocate}");
                return;
            }

            LayoutButtons(btnZoomIn, btnZoomOut, btnLocate);

            BindRuntimeReferences(
                manager,
                questNavigator,
                interaction,
                routeManager,
                mapBgImage,
                markersRt,
                mapPivotRt,
                contentRootRt,
                maskRt);

            BindButtonEvents(btnZoomIn, btnZoomOut, btnLocate, interaction);

            ApplyGeneratedTestResources(
                manager,
                questNavigator,
                generatedConfig,
                defaultMarkerPrefab,
                questMarkerPrefab);

            GameObject testPlayer = GetOrCreateTestPlayer();
            if (testPlayer == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 生成失败: 测试玩家创建失败");
                return;
            }

            BindTestPlayerToMinimap(testPlayer, generatedConfig, interaction, defaultMarkerPrefab);

            EditorUtility.SetDirty(root);
            EditorUtility.SetDirty(maskView);
            EditorUtility.SetDirty(routeLine);
            EditorUtility.SetDirty(controls);
            EditorUtility.SetDirty(canvas.gameObject);
            EditorUtility.SetDirty(testPlayer);
            EditorUtility.SetDirty(generatedConfig);

            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = root;
            EditorSceneManager.MarkAllScenesDirty();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                "[MinimapUIBuilderEditor] 默认小地图UI与测试链路已生成完成。\n" +
                "当前生成内容包括：\n" +
                "1. 小地图完整UI结构\n" +
                "2. 自动绑定的运行时组件引用\n" +
                "3. 自动生成的测试 MapConfig\n" +
                "4. 自动生成的方向更明确的默认 Marker Prefab\n" +
                "5. 自动生成的任务 Marker Prefab\n" +
                "6. 自动生成的测试底图 Sprite\n" +
                "7. 自动生成的带世界前向指示的测试玩家对象\n" +
                "现在可直接进入 Play 模式进行缩放、定位与模式2旋转观感测试。");
        }

        [MenuItem(DeleteGeneratedMenuPath, priority = 1002)]
        public static void DeleteGeneratedTestAssets()
        {
            if (!AssetDatabase.IsValidFolder(GeneratedRootFolder))
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 删除失败: 目录不存在，path={GeneratedRootFolder}");
                return;
            }

            bool deleted = AssetDatabase.DeleteAsset(GeneratedRootFolder);
            if (!deleted)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 删除失败: 无法删除目录，path={GeneratedRootFolder}");
                return;
            }

            AssetDatabase.Refresh();
            Debug.Log($"[MinimapUIBuilderEditor] 已删除自动生成测试资源目录，path={GeneratedRootFolder}");
        }

        #region 资源生成

        private static void EnsureGeneratedFolders()
        {
            CreateFolderIfMissing("Assets");
            CreateFolderIfMissing("Assets/GamePlay");
            CreateFolderIfMissing("Assets/GamePlay/Modules");
            CreateFolderIfMissing("Assets/GamePlay/Modules/Minimap");
            CreateFolderIfMissing(GeneratedRootFolder);
        }

        private static void CreateFolderIfMissing(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            int lastSlashIndex = path.LastIndexOf('/');
            if (lastSlashIndex <= 0)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建目录失败: 路径非法，path={path}");
                return;
            }

            string parent = path.Substring(0, lastSlashIndex);
            string folderName = path.Substring(lastSlashIndex + 1);

            if (!AssetDatabase.IsValidFolder(parent))
            {
                CreateFolderIfMissing(parent);
            }

            if (!AssetDatabase.IsValidFolder(parent))
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建目录失败: 父目录不存在，parent={parent}, path={path}");
                return;
            }

            AssetDatabase.CreateFolder(parent, folderName);
        }

        private static MapConfig GetOrCreateMapConfig()
        {
            MapConfig config = AssetDatabase.LoadAssetAtPath<MapConfig>(GeneratedConfigPath);
            if (config != null)
            {
                ConfigureGeneratedMapConfig(config);
                EditorUtility.SetDirty(config);
                return config;
            }

            config = ScriptableObject.CreateInstance<MapConfig>();
            if (config == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建 MapConfig 失败: ScriptableObject 创建返回空，path={GeneratedConfigPath}");
                return null;
            }

            config.name = "AutoTest_MapConfig";
            ConfigureGeneratedMapConfig(config);

            AssetDatabase.CreateAsset(config, GeneratedConfigPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            MapConfig savedConfig = AssetDatabase.LoadAssetAtPath<MapConfig>(GeneratedConfigPath);
            if (savedConfig == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建 MapConfig 失败: 资源保存后重新加载为空，path={GeneratedConfigPath}");
                return null;
            }

            return savedConfig;
        }

        private static void ConfigureGeneratedMapConfig(MapConfig config)
        {
            if (config == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 配置 MapConfig 失败: config 为空");
                return;
            }

            config.mode = MinimapMode.PlayerCenter_FixedNorth;
            config.shape = MapConfig.MapShape.Rectangle;
            config.minX = -100f;
            config.maxX = 100f;
            config.minZ = -100f;
            config.maxZ = 100f;
            config.mapUIWidth = DefaultMapSize;
            config.mapUIHeight = DefaultMapSize;
            config.flipHorizontal = false;
            config.flipVertical = false;
        }

        private static Sprite GetOrCreateBackgroundSprite()
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(GeneratedBgTexturePath);
            if (texture == null)
            {
                texture = CreateAndSaveBackgroundTexture();
            }

            if (texture == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 获取测试底图失败: texture 为空，path={GeneratedBgTexturePath}");
                return null;
            }

            Sprite singleSprite = AssetDatabase.LoadAssetAtPath<Sprite>(GeneratedBgTexturePath);
            if (singleSprite == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 获取测试底图失败: Sprite 为空，path={GeneratedBgTexturePath}");
                return null;
            }

            return singleSprite;
        }

        private static Texture2D CreateAndSaveBackgroundTexture()
        {
            Texture2D texture = new Texture2D(BgTextureSize, BgTextureSize, TextureFormat.RGBA32, false);
            if (texture == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建测试底图失败: Texture2D 创建返回空");
                return null;
            }

            Color background = new Color(0.16f, 0.18f, 0.2f, 1f);
            Color grid = new Color(0.26f, 0.3f, 0.34f, 1f);
            Color center = new Color(0.55f, 0.8f, 1f, 1f);

            for (int y = 0; y < BgTextureSize; y++)
            {
                for (int x = 0; x < BgTextureSize; x++)
                {
                    Color color = background;

                    bool isGridX = x % 32 == 0;
                    bool isGridY = y % 32 == 0;
                    if (isGridX || isGridY)
                    {
                        color = grid;
                    }

                    bool isCenterCrossX = Mathf.Abs(x - BgTextureSize / 2) <= 1;
                    bool isCenterCrossY = Mathf.Abs(y - BgTextureSize / 2) <= 1;
                    if (isCenterCrossX || isCenterCrossY)
                    {
                        color = center;
                    }

                    texture.SetPixel(x, y, color);
                }
            }

            texture.Apply();

            byte[] pngBytes = texture.EncodeToPNG();
            if (pngBytes == null || pngBytes.Length == 0)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建测试底图失败: PNG 编码结果为空");
                Object.DestroyImmediate(texture);
                return null;
            }

            File.WriteAllBytes(GeneratedBgTexturePath, pngBytes);
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(GeneratedBgTexturePath, ImportAssetOptions.ForceUpdate);

            TextureImporter importer = AssetImporter.GetAtPath(GeneratedBgTexturePath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建测试底图失败: TextureImporter 获取失败，path={GeneratedBgTexturePath}");
                return null;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();

            Texture2D savedTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(GeneratedBgTexturePath);
            if (savedTexture == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建测试底图失败: 贴图重新加载失败，path={GeneratedBgTexturePath}");
                return null;
            }

            return savedTexture;
        }

        private static MapMarker GetOrCreateDefaultMarkerPrefab()
        {
            MapMarker prefab = AssetDatabase.LoadAssetAtPath<MapMarker>(GeneratedMarkerPrefabPath);
            if (prefab != null)
            {
                return prefab;
            }

            GameObject root = new GameObject("AutoTest_DefaultMarker", typeof(RectTransform), typeof(CanvasGroup),
                typeof(Image), typeof(MapMarker));
            if (root == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建默认 Marker Prefab 失败: 根节点创建失败");
                return null;
            }

            RectTransform rootRt = root.GetComponent<RectTransform>();
            CanvasGroup cg = root.GetComponent<CanvasGroup>();
            Image rootImage = root.GetComponent<Image>();
            MapMarker marker = root.GetComponent<MapMarker>();

            if (rootRt == null || cg == null || rootImage == null || marker == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建默认 Marker Prefab 失败: 组件不完整，rootRt={rootRt}, cg={cg}, rootImage={rootImage}, marker={marker}");
                Object.DestroyImmediate(root);
                return null;
            }

            rootRt.anchorMin = new Vector2(0.5f, 0.5f);
            rootRt.anchorMax = new Vector2(0.5f, 0.5f);
            rootRt.pivot = new Vector2(0.5f, 0.5f);
            rootRt.sizeDelta = new Vector2(24f, 24f);
            rootRt.anchoredPosition = Vector2.zero;
            rootRt.localScale = Vector3.one;
            rootRt.localRotation = Quaternion.identity;

            rootImage.sprite = null;
            rootImage.color = new Color(0.18f, 0.85f, 0.18f, 1f);
            rootImage.raycastTarget = false;
            marker.iconImage = rootImage;

            GameObject arrow = new GameObject("Direction Arrow", typeof(RectTransform), typeof(Image));
            if (arrow == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建默认 Marker Prefab 失败: Arrow 节点创建失败");
                Object.DestroyImmediate(root);
                return null;
            }

            arrow.transform.SetParent(root.transform, false);

            RectTransform arrowRt = arrow.GetComponent<RectTransform>();
            Image arrowImage = arrow.GetComponent<Image>();

            if (arrowRt == null || arrowImage == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建默认 Marker Prefab 失败: Arrow 组件不完整，arrowRt={arrowRt}, arrowImage={arrowImage}");
                Object.DestroyImmediate(root);
                return null;
            }

            arrowRt.anchorMin = new Vector2(0.5f, 0.5f);
            arrowRt.anchorMax = new Vector2(0.5f, 0.5f);
            arrowRt.pivot = new Vector2(0.5f, 0.1f);
            arrowRt.sizeDelta = new Vector2(10f, 14f);
            arrowRt.anchoredPosition = new Vector2(0f, 8f);
            arrowRt.localScale = Vector3.one;
            arrowRt.localRotation = Quaternion.identity;

            arrowImage.sprite = null;
            arrowImage.color = Color.white;
            arrowImage.raycastTarget = false;

            marker.rotatingPart = arrowRt;

            PrefabUtility.SaveAsPrefabAsset(root, GeneratedMarkerPrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            MapMarker savedPrefab = AssetDatabase.LoadAssetAtPath<MapMarker>(GeneratedMarkerPrefabPath);
            if (savedPrefab == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建默认 Marker Prefab 失败: 保存后重新加载为空，path={GeneratedMarkerPrefabPath}");
                return null;
            }

            return savedPrefab;
        }

        private static MapMarker GetOrCreateQuestMarkerPrefab()
        {
            MapMarker prefab = AssetDatabase.LoadAssetAtPath<MapMarker>(GeneratedQuestMarkerPrefabPath);
            if (prefab != null)
            {
                return prefab;
            }

            GameObject root = new GameObject("AutoTest_QuestMarker", typeof(RectTransform), typeof(CanvasGroup),
                typeof(Image), typeof(MapMarker));
            if (root == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建任务 Marker Prefab 失败: 根节点创建失败");
                return null;
            }

            RectTransform rootRt = root.GetComponent<RectTransform>();
            CanvasGroup cg = root.GetComponent<CanvasGroup>();
            Image rootImage = root.GetComponent<Image>();
            MapMarker marker = root.GetComponent<MapMarker>();

            if (rootRt == null || cg == null || rootImage == null || marker == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建任务 Marker Prefab 失败: 组件不完整，rootRt={rootRt}, cg={cg}, rootImage={rootImage}, marker={marker}");
                Object.DestroyImmediate(root);
                return null;
            }

            rootRt.anchorMin = new Vector2(0.5f, 0.5f);
            rootRt.anchorMax = new Vector2(0.5f, 0.5f);
            rootRt.pivot = new Vector2(0.5f, 0.5f);
            rootRt.sizeDelta = new Vector2(26f, 26f);
            rootRt.anchoredPosition = Vector2.zero;
            rootRt.localScale = Vector3.one;
            rootRt.localRotation = Quaternion.identity;

            rootImage.sprite = null;
            rootImage.color = new Color(1f, 0.85f, 0.2f, 1f);
            rootImage.raycastTarget = false;

            marker.iconImage = rootImage;
            marker.rotatingPart = null;

            PrefabUtility.SaveAsPrefabAsset(root, GeneratedQuestMarkerPrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            MapMarker savedPrefab = AssetDatabase.LoadAssetAtPath<MapMarker>(GeneratedQuestMarkerPrefabPath);
            if (savedPrefab == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建任务 Marker Prefab 失败: 保存后重新加载为空，path={GeneratedQuestMarkerPrefabPath}");
                return null;
            }

            return savedPrefab;
        }

        #endregion

        #region 场景对象生成

        private static Canvas GetOrCreateCanvas()
        {
            Canvas canvas = Object.FindObjectOfType<Canvas>();
            if (canvas != null)
            {
                return canvas;
            }

            GameObject canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            Undo.RegisterCreatedObjectUndo(canvasGo, "Create Canvas");

            Canvas createdCanvas = canvasGo.GetComponent<Canvas>();
            if (createdCanvas == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建 Canvas 失败: Canvas 组件不存在");
                return null;
            }

            createdCanvas.renderMode = RenderMode.ScreenSpaceOverlay;

            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建 Canvas 失败: CanvasScaler 组件不存在");
                return null;
            }

            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            return createdCanvas;
        }

        private static void EnsureEventSystem()
        {
            EventSystem eventSystem = Object.FindObjectOfType<EventSystem>();
            if (eventSystem != null)
            {
                return;
            }

            GameObject eventSystemGo =
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            Undo.RegisterCreatedObjectUndo(eventSystemGo, "Create EventSystem");
        }

        private static GameObject GetOrCreateTestPlayer()
        {
            GameObject existing = GameObject.Find(TestPlayerName);
            if (existing != null)
            {
                EnsureForwardArrow(existing.transform);
                EnsureMapEntity(existing);
                return existing;
            }

            GameObject player = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            if (player == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建测试玩家失败: Primitive 创建返回空，name={TestPlayerName}");
                return null;
            }

            Undo.RegisterCreatedObjectUndo(player, "Create Minimap Test Player");
            player.name = TestPlayerName;
            player.transform.position = Vector3.zero;
            player.transform.rotation = Quaternion.identity;
            player.transform.localScale = Vector3.one;

            Renderer renderer = player.GetComponent<Renderer>();
            if (renderer != null && renderer.sharedMaterial != null)
            {
                renderer.sharedMaterial.color = new Color(0.2f, 0.85f, 0.2f, 1f);
            }

            EnsureForwardArrow(player.transform);
            EnsureMapEntity(player);

            return player;
        }

        private static void EnsureForwardArrow(Transform playerRoot)
        {
            if (playerRoot == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 创建前向指示失败: playerRoot 为空");
                return;
            }

            Transform existing = playerRoot.Find(TestPlayerForwardName);
            if (existing != null)
            {
                ConfigureForwardArrow(existing);
                return;
            }

            GameObject arrow = GameObject.CreatePrimitive(PrimitiveType.Cube);
            if (arrow == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建前向指示失败: Arrow 创建返回空，player={playerRoot.name}");
                return;
            }

            Undo.RegisterCreatedObjectUndo(arrow, "Create Forward Arrow");
            arrow.name = TestPlayerForwardName;
            arrow.transform.SetParent(playerRoot, false);

            Collider arrowCollider = arrow.GetComponent<Collider>();
            if (arrowCollider != null)
            {
                Object.DestroyImmediate(arrowCollider);
            }

            ConfigureForwardArrow(arrow.transform);

            Renderer renderer = arrow.GetComponent<Renderer>();
            if (renderer != null && renderer.sharedMaterial != null)
            {
                renderer.sharedMaterial.color = new Color(1f, 0.95f, 0.2f, 1f);
            }
        }

        private static void ConfigureForwardArrow(Transform arrow)
        {
            if (arrow == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 配置前向指示失败: arrow 为空");
                return;
            }

            arrow.localPosition = new Vector3(0f, 0.9f, 0.75f);
            arrow.localRotation = Quaternion.identity;
            arrow.localScale = new Vector3(0.2f, 0.2f, 0.8f);
        }

        private static void EnsureMapEntity(GameObject player)
        {
            if (player == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 配置测试玩家失败: player 为空");
                return;
            }

            MapEntity entity = AddOrGetComponent<MapEntity>(player);
            if (entity == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 配置测试玩家失败: 无法挂载 MapEntity，player={player.name}");
                return;
            }

            entity.isMainPlayer = true;
            entity.syncRotation = true;
            entity.rotationOffset = 0f;
            entity.clampToBorder = true;
            entity.hideOutOfBounds = false;
            entity.iconColor = Color.green;
        }

        private static void BindTestPlayerToMinimap(GameObject testPlayer, MapConfig config,
            MinimapInteraction interaction, MapMarker defaultMarkerPrefab)
        {
            if (testPlayer == null || config == null || interaction == null || defaultMarkerPrefab == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 绑定测试玩家失败: testPlayer={testPlayer}, config={config}, interaction={interaction}, defaultMarkerPrefab={defaultMarkerPrefab}");
                return;
            }

            Transform playerTransform = testPlayer.transform;
            if (playerTransform == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 绑定测试玩家失败: playerTransform 为空，testPlayer={testPlayer.name}");
                return;
            }

            Vector3 clampedPos = playerTransform.position;
            clampedPos.x = Mathf.Clamp(clampedPos.x, config.minX + 5f, config.maxX - 5f);
            clampedPos.z = Mathf.Clamp(clampedPos.z, config.minZ + 5f, config.maxZ - 5f);
            clampedPos.y = 0f;
            playerTransform.position = clampedPos;

            MapEntity entity = testPlayer.GetComponent<MapEntity>();
            if (entity == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 绑定测试玩家失败: 测试玩家缺失 MapEntity，player={testPlayer.name}");
                return;
            }

            entity.customMarkerPrefab = defaultMarkerPrefab;
            entity.rotationOffset = 0f;
            entity.syncRotation = true;
            entity.isMainPlayer = true;

            interaction.playerTarget = playerTransform;
            interaction.referenceCamera = Camera.main != null ? Camera.main.transform : playerTransform;
        }

        private static GameObject CreateUIObject(string objectName, Transform parent)
        {
            if (parent == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建UI对象失败: parent 为空，objectName={objectName}");
                return null;
            }

            GameObject go = new GameObject(objectName, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, $"Create {objectName}");
            go.transform.SetParent(parent, false);
            return go;
        }

        #endregion

        #region 节点配置

        private static void ConfigureRoot(RectTransform rt, Image image)
        {
            if (rt == null || image == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 配置根节点失败: rt={rt}, image={image}");
                return;
            }

            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(380f, 380f);
            rt.anchoredPosition = new Vector2(-20f, -20f);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;

            image.color = new Color(0f, 0f, 0f, 0.22f);
            image.raycastTarget = false;
        }

        private static void ConfigureMaskView(RectTransform rt, Image image, Mask mask)
        {
            if (rt == null || image == null || mask == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 配置 Mask View 失败: rt={rt}, image={image}, mask={mask}");
                return;
            }

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(320f, 320f);
            rt.anchoredPosition = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;

            image.color = new Color(1f, 1f, 1f, 0.06f);
            image.raycastTarget = true;
            mask.showMaskGraphic = true;
        }

        private static void ConfigureCenteredRect(RectTransform rt, float width, float height)
        {
            if (rt == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 配置居中节点失败: rt 为空，width={width}, height={height}");
                return;
            }

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
        }

        private static void ConfigureMapImage(Image image)
        {
            if (image == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 配置 Map Image 失败: image 为空");
                return;
            }

            image.color = Color.white;
            image.raycastTarget = false;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
        }

        private static void ConfigureRouteRenderer(UIMapLineRenderer renderer)
        {
            if (renderer == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 配置路线渲染器失败: renderer 为空");
                return;
            }

            renderer.color = new Color(1f, 0.85f, 0.2f, 1f);
            renderer.thickness = 4f;
            renderer.raycastTarget = false;
        }

        private static void ConfigureControlsRoot(RectTransform rt)
        {
            if (rt == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 配置 Controls 失败: rt 为空");
                return;
            }

            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(190f, 50f);
            rt.anchoredPosition = new Vector2(-10f, 10f);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
        }

        #endregion

        #region 按钮构建

        private static GameObject CreateButton(Transform parent, string buttonName, string labelText)
        {
            if (parent == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建按钮失败: parent 为空，buttonName={buttonName}");
                return null;
            }

            GameObject buttonGo = CreateUIObject(buttonName, parent);
            if (buttonGo == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建按钮失败: buttonGo 为空，buttonName={buttonName}");
                return null;
            }

            RectTransform rt = GetRectTransform(buttonGo);
            Image image = AddOrGetComponent<Image>(buttonGo);
            Button button = AddOrGetComponent<Button>(buttonGo);

            if (rt == null || image == null || button == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建按钮失败: 按钮组件不完整，buttonName={buttonName}, rt={rt}, image={image}, button={button}");
                return null;
            }

            ConfigureButtonRect(rt);

            image.color = new Color(0.16f, 0.16f, 0.16f, 0.92f);
            image.raycastTarget = true;

            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.92f, 0.92f, 0.92f, 1f);
            colors.pressedColor = new Color(0.72f, 0.72f, 0.72f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
            button.colors = colors;

            CreateButtonLabel(buttonGo.transform, labelText);
            return buttonGo;
        }

        private static void ConfigureButtonRect(RectTransform rt)
        {
            if (rt == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 配置按钮失败: rt 为空");
                return;
            }

            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(50f, 38f);
            rt.anchoredPosition = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
        }

        private static void CreateButtonLabel(Transform parent, string labelText)
        {
            if (parent == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建按钮文本失败: parent 为空，labelText={labelText}");
                return;
            }

            GameObject textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            Undo.RegisterCreatedObjectUndo(textGo, "Create Button Text");
            textGo.transform.SetParent(parent, false);

            RectTransform textRt = textGo.GetComponent<RectTransform>();
            Text text = textGo.GetComponent<Text>();

            if (textRt == null || text == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 创建按钮文本失败: textRt={textRt}, text={text}, labelText={labelText}");
                return;
            }

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 创建按钮文本失败: 无法获取内置字体 LegacyRuntime.ttf，labelText={labelText}");
                return;
            }

            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.pivot = new Vector2(0.5f, 0.5f);
            textRt.offsetMin = Vector2.zero;
            textRt.offsetMax = Vector2.zero;
            textRt.localScale = Vector3.one;
            textRt.localRotation = Quaternion.identity;

            text.text = labelText;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.fontSize = 18;
            text.raycastTarget = false;
            text.font = font;
        }

        private static void LayoutButtons(GameObject btnZoomIn, GameObject btnZoomOut, GameObject btnLocate)
        {
            if (btnZoomIn == null || btnZoomOut == null || btnLocate == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 按钮布局失败: btnZoomIn={btnZoomIn}, btnZoomOut={btnZoomOut}, btnLocate={btnLocate}");
                return;
            }

            RectTransform rtZoomIn = GetRectTransform(btnZoomIn);
            RectTransform rtZoomOut = GetRectTransform(btnZoomOut);
            RectTransform rtLocate = GetRectTransform(btnLocate);

            if (rtZoomIn == null || rtZoomOut == null || rtLocate == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 按钮布局失败: RectTransform 缺失，rtZoomIn={rtZoomIn}, rtZoomOut={rtZoomOut}, rtLocate={rtLocate}");
                return;
            }

            rtZoomIn.anchoredPosition = new Vector2(0f, 0f);
            rtZoomOut.anchoredPosition = new Vector2(58f, 0f);
            rtLocate.sizeDelta = new Vector2(72f, 38f);
            rtLocate.anchoredPosition = new Vector2(116f, 0f);
        }

        #endregion

        #region 字段绑定

        private static void BindRuntimeReferences(
            MinimapManager manager,
            QuestNavigator questNavigator,
            MinimapInteraction interaction,
            MinimapRouteManager routeManager,
            Image mapBgImage,
            RectTransform markersRt,
            RectTransform mapPivotRt,
            RectTransform contentRootRt,
            RectTransform viewportRt)
        {
            if (manager == null || questNavigator == null || interaction == null || routeManager == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 引用绑定失败: manager={manager}, questNavigator={questNavigator}, interaction={interaction}, routeManager={routeManager}");
                return;
            }

            manager.interaction = interaction;
            manager.questNavigator = questNavigator;
            manager.mapBackgroundImage = mapBgImage;
            manager.markersContainer = markersRt;

            interaction.mapPivot = mapPivotRt;
            interaction.contentRoot = contentRootRt;
            interaction.viewportRect = viewportRt;

            questNavigator.routeManager = routeManager;
        }

        private static void BindButtonEvents(
            GameObject btnZoomIn,
            GameObject btnZoomOut,
            GameObject btnLocate,
            MinimapInteraction interaction)
        {
            if (interaction == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 按钮事件绑定失败: interaction 为空");
                return;
            }

            Button zoomInButton = btnZoomIn != null ? btnZoomIn.GetComponent<Button>() : null;
            Button zoomOutButton = btnZoomOut != null ? btnZoomOut.GetComponent<Button>() : null;
            Button locateButton = btnLocate != null ? btnLocate.GetComponent<Button>() : null;

            if (zoomInButton == null || zoomOutButton == null || locateButton == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 按钮事件绑定失败: zoomInButton={zoomInButton}, zoomOutButton={zoomOutButton}, locateButton={locateButton}");
                return;
            }

            zoomInButton.onClick.RemoveAllListeners();
            zoomOutButton.onClick.RemoveAllListeners();
            locateButton.onClick.RemoveAllListeners();

            UnityEventTools.AddPersistentListener(zoomInButton.onClick, interaction.OnZoomInClick);
            UnityEventTools.AddPersistentListener(zoomOutButton.onClick, interaction.OnZoomOutClick);
            UnityEventTools.AddPersistentListener(locateButton.onClick, interaction.LocatePlayer);
        }

        private static void ApplyGeneratedTestResources(
            MinimapManager manager,
            QuestNavigator questNavigator,
            MapConfig generatedConfig,
            MapMarker defaultMarkerPrefab,
            MapMarker questMarkerPrefab)
        {
            if (manager == null || questNavigator == null || generatedConfig == null || defaultMarkerPrefab == null)
            {
                Debug.LogError(
                    $"[MinimapUIBuilderEditor] 测试资源绑定失败: manager={manager}, questNavigator={questNavigator}, generatedConfig={generatedConfig}, defaultMarkerPrefab={defaultMarkerPrefab}");
                return;
            }

            manager.mapConfig = generatedConfig;
            manager.defaultMarkerPrefab = defaultMarkerPrefab;

            questNavigator.questMarkerPrefab = questMarkerPrefab;
            questNavigator.questColor = Color.yellow;
            questNavigator.clampToBorder = true;
        }

        #endregion

        #region 通用工具

        private static RectTransform GetRectTransform(GameObject go)
        {
            if (go == null)
            {
                Debug.LogError("[MinimapUIBuilderEditor] 获取 RectTransform 失败: go 为空");
                return null;
            }

            RectTransform rt = go.GetComponent<RectTransform>();
            if (rt == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 获取 RectTransform 失败: 物体 {go.name} 缺失 RectTransform");
                return null;
            }

            return rt;
        }

        private static T AddOrGetComponent<T>(GameObject go) where T : Component
        {
            if (go == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 获取组件失败: go 为空，componentType={typeof(T).Name}");
                return null;
            }

            T comp = go.GetComponent<T>();
            if (comp != null)
            {
                return comp;
            }

            comp = Undo.AddComponent<T>(go);
            if (comp == null)
            {
                Debug.LogError($"[MinimapUIBuilderEditor] 添加组件失败: 物体 {go.name} 无法添加组件 {typeof(T).Name}");
                return null;
            }

            return comp;
        }

        #endregion
    }
}