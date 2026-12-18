using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 観戦カメラの実況文言カタログアセット生成および現在シーンへの字幕UIセットアップを行うEditorユーティリティ。
/// </summary>
public static class SpectatorCommentarySetupEditor
{
	private const string m_CatalogFolderPath = "Assets/Resources/Spectator";
	private const string m_CatalogAssetPath = "Assets/Resources/Spectator/SpectatorCommentaryCatalog.asset";
	private const string m_SubtitlePanelName = "CommentarySubtitlePanel";

	/// <summary>
	/// スポーツ中継風の実況文言カタログアセットを作成または取得します。
	/// </summary>
	[MenuItem("Tools/Spectator/実況文言カタログを作成")]
	public static SpectatorCommentaryCatalog CreateOrLoadCatalogAsset()
	{
		SpectatorCommentaryCatalog existing = AssetDatabase.LoadAssetAtPath<SpectatorCommentaryCatalog>(m_CatalogAssetPath);
		if (existing != null)
		{
			Selection.activeObject = existing;
			EditorGUIUtility.PingObject(existing);
			return existing;
		}

		EnsureAssetFolder(m_CatalogFolderPath);

		SpectatorCommentaryCatalog catalog = ScriptableObject.CreateInstance<SpectatorCommentaryCatalog>();
		catalog.PopulateDefaultSportTemplates();

		AssetDatabase.CreateAsset(catalog, m_CatalogAssetPath);
		AssetDatabase.SaveAssets();
		AssetDatabase.Refresh();

		Selection.activeObject = catalog;
		EditorGUIUtility.PingObject(catalog);
		Debug.Log($"[SpectatorCommentarySetup] 実況文言カタログを作成しました: {m_CatalogAssetPath}");
		return catalog;
	}

	/// <summary>
	/// 現在のシーンにある観戦マネージャーと観戦Canvasへ実況システムを一括セットアップします。
	/// </summary>
	[MenuItem("Tools/Spectator/実況システムをシーンへセットアップ")]
	public static void SetupCommentaryInActiveScene()
	{
		SpectatorCommentaryCatalog catalog = CreateOrLoadCatalogAsset();

		SpectatorDisplayManager displayManager = Object.FindFirstObjectByType<SpectatorDisplayManager>(FindObjectsInactive.Include);
		if (displayManager == null)
		{
			Debug.LogError("[SpectatorCommentarySetup] シーン内にSpectatorDisplayManagerが見つかりません。GameSceneを開いた状態で実行してください。");
			return;
		}

		GameObject managerObj = displayManager.gameObject;

		SpectatorCommentaryRelay relay = managerObj.GetComponent<SpectatorCommentaryRelay>();
		if (relay == null)
		{
			relay = Undo.AddComponent<SpectatorCommentaryRelay>(managerObj);
		}

		SpectatorCommentaryController controller = managerObj.GetComponent<SpectatorCommentaryController>();
		if (controller == null)
		{
			controller = Undo.AddComponent<SpectatorCommentaryController>(managerObj);
		}

		SpectatorCommentaryUIController uiController = SetupSubtitleUI(displayManager);

		SerializedObject controllerSo = new SerializedObject(controller);
		controllerSo.FindProperty("m_Catalog").objectReferenceValue = catalog;
		if (uiController != null)
		{
			controllerSo.FindProperty("m_UIController").objectReferenceValue = uiController;
		}
		controllerSo.ApplyModifiedProperties();

		EditorUtility.SetDirty(managerObj);
		if (uiController != null)
		{
			EditorUtility.SetDirty(uiController.gameObject);
		}

		EditorSceneManager.MarkSceneDirty(managerObj.scene);
		Selection.activeObject = controller;
		Debug.Log("[SpectatorCommentarySetup] 観戦実況システムのシーンセットアップが完了しました。シーンを保存してください。");
	}

	private static SpectatorCommentaryUIController SetupSubtitleUI(SpectatorDisplayManager displayManager)
	{
		SpectatorCommentaryUIController existingUi = Object.FindFirstObjectByType<SpectatorCommentaryUIController>(FindObjectsInactive.Include);
		if (existingUi != null)
		{
			return existingUi;
		}

		SerializedObject displaySo = new SerializedObject(displayManager);
		GameObject uiRoot = displaySo.FindProperty("m_SpectatorUIRoot").objectReferenceValue as GameObject;
		if (uiRoot == null)
		{
			SpectatorOverlayUIController overlay = Object.FindFirstObjectByType<SpectatorOverlayUIController>(FindObjectsInactive.Include);
			if (overlay != null)
			{
				uiRoot = overlay.gameObject;
			}
		}

		if (uiRoot == null)
		{
			Debug.LogWarning("[SpectatorCommentarySetup] SpectatorUIRootが見つからないため字幕UIは作成されませんでした。");
			return null;
		}

		Canvas targetCanvas = uiRoot.GetComponentInChildren<Canvas>(true);
		Transform parentTransform = targetCanvas != null ? targetCanvas.transform : uiRoot.transform;

		TMP_Text referenceTmp = uiRoot.GetComponentInChildren<TMP_Text>(true);

		GameObject panelObj = new GameObject(m_SubtitlePanelName, typeof(RectTransform), typeof(CanvasGroup), typeof(UnityEngine.UI.Image), typeof(SpectatorCommentaryUIController));
		Undo.RegisterCreatedObjectUndo(panelObj, "Create Commentary Subtitle Panel");
		panelObj.transform.SetParent(parentTransform, false);
		panelObj.layer = parentTransform.gameObject.layer;

		RectTransform panelRect = panelObj.GetComponent<RectTransform>();
		panelRect.anchorMin = new Vector2(0.5f, 0.0f);
		panelRect.anchorMax = new Vector2(0.5f, 0.0f);
		panelRect.pivot = new Vector2(0.5f, 0.5f);
		panelRect.anchoredPosition = new Vector2(0f, 195f);
		panelRect.sizeDelta = new Vector2(1180f, 92f);

		UnityEngine.UI.Image bgImage = panelObj.GetComponent<UnityEngine.UI.Image>();
		bgImage.color = new Color(0.05f, 0.07f, 0.12f, 0.72f);
		bgImage.raycastTarget = false;

		GameObject textObj = new GameObject("CommentaryText", typeof(RectTransform), typeof(TextMeshProUGUI));
		textObj.transform.SetParent(panelObj.transform, false);
		textObj.layer = panelObj.layer;

		RectTransform textRect = textObj.GetComponent<RectTransform>();
		textRect.anchorMin = Vector2.zero;
		textRect.anchorMax = Vector2.one;
		textRect.offsetMin = new Vector2(28f, 12f);
		textRect.offsetMax = new Vector2(-28f, -12f);

		TextMeshProUGUI tmp = textObj.GetComponent<TextMeshProUGUI>();
		tmp.text = string.Empty;
		tmp.fontSize = 32f;
		tmp.alignment = TextAlignmentOptions.Center;
		tmp.textWrappingMode = TextWrappingModes.Normal;
		tmp.raycastTarget = false;
		if (referenceTmp != null && referenceTmp.font != null)
		{
			tmp.font = referenceTmp.font;
		}

		SpectatorCommentaryUIController uiController = panelObj.GetComponent<SpectatorCommentaryUIController>();
		SerializedObject uiSo = new SerializedObject(uiController);
		uiSo.FindProperty("m_CommentaryText").objectReferenceValue = tmp;
		uiSo.FindProperty("m_CanvasGroup").objectReferenceValue = panelObj.GetComponent<CanvasGroup>();
		uiSo.FindProperty("m_PanelRoot").objectReferenceValue = panelObj;
		uiSo.FindProperty("m_CharactersPerSecond").floatValue = 28.0f;
		uiSo.FindProperty("m_FadeInDuration").floatValue = 0.18f;
		uiSo.FindProperty("m_FadeOutDuration").floatValue = 0.4f;
		uiSo.FindProperty("m_DefaultDisplayDurationSeconds").floatValue = 3.5f;
		uiSo.ApplyModifiedProperties();

		return uiController;
	}

	private static void EnsureAssetFolder(string folderPath)
	{
		if (AssetDatabase.IsValidFolder(folderPath))
		{
			return;
		}

		string[] parts = folderPath.Split('/');
		string current = parts[0];
		for (int i = 1; i < parts.Length; i++)
		{
			string next = Path.Combine(current, parts[i]).Replace('\\', '/');
			if (!AssetDatabase.IsValidFolder(next))
			{
				AssetDatabase.CreateFolder(current, parts[i]);
			}
			current = next;
		}
	}
}
