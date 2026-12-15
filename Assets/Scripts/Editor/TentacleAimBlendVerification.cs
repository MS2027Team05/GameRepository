using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 実際のAnimatorとメッシュ切り替え後の頂点を、元素材から生成した姿勢と比較します。
/// </summary>
public static class TentacleAimBlendVerification
{
	private const BindingFlags m_PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

	public static void Verify(TentacleAimBlendBaker.Result result, bool hasBall = false)
	{
		PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
		GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
		SerializedProperty animators = new SerializedObject(prefab.GetComponent<PlayerAnimationController>()).FindProperty("m_TentacleAnimators");
		Vector2[] inputs = { Vector2.zero, Vector2.up, Vector2.down, Vector2.left, Vector2.right,
			new Vector2(-1f, 1f).normalized, new Vector2(1f, 1f).normalized,
			new Vector2(-1f, -1f).normalized, new Vector2(1f, -1f).normalized, Vector2.up * 0.25f };
		float maxError = 0f;
		float sourceError = 0f;
		for (int model = 0; model < animators.arraySize; model++)
		{
			Animator source = (Animator)animators.GetArrayElementAtIndex(model).objectReferenceValue;
			sourceError = Mathf.Max(sourceError, TentacleAimBlendSourceVerification.Verify(source, result, catalog, hasBall));
			GameObject clone = Object.Instantiate(source.gameObject);
			Mesh baked = new Mesh();
			try
			{
				clone.hideFlags = HideFlags.HideAndDontSave;
				clone.SetActive(true);
				Animator animator = clone.GetComponent<Animator>();
				animator.enabled = true;
				animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
				animator.Rebind(); animator.Update(0f);
				TentacleMeshController controller = clone.GetComponent<TentacleMeshController>();
				typeof(TentacleMeshController).GetMethod("Awake", m_PrivateInstance).Invoke(controller, null);
				SkinnedMeshRenderer renderer = (SkinnedMeshRenderer)typeof(TentacleMeshController).GetField("m_Renderer", m_PrivateInstance).GetValue(controller);
				PlayerAnimationPlayback playback = new PlayerAnimationPlayback(animator, true);
				PlayerAnimationState state = new PlayerAnimationState { m_Animation = EPlayerAnimation.SpecialMoveStandby, m_Version = 1 };
				float duration = catalog.Get(state.m_Animation).GetDuration(hasBall);
				foreach (Vector2 input in inputs)
					foreach (float phase in new[] { 0f, 0.25f, 0.5f, 0.75f, 0.9999f })
					{
						playback.SetAimBlendInput(input);
						playback.Evaluate(playback.Render(0, state, catalog, phase * duration, true, hasBall));
						controller.RefreshMesh();
						Require(renderer.sharedMesh == result.Mesh && renderer.enabled, "共通メッシュを表示すること");
						Require(Mathf.Abs(animator.GetFloat(PlayerAimBlendSettings.HorizontalHash) - input.x) < 0.0001f &&
							Mathf.Abs(animator.GetFloat(PlayerAimBlendSettings.VerticalHash) - input.y) < 0.0001f, "メッシュ再設定後も方向入力が保持されること");
						AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);
						float[] weights = new float[5];
						foreach (AnimatorClipInfo clip in clips)
						{
							int direction = Array.IndexOf(result.Clips, clip.clip);
							if (direction >= 0) weights[direction] += clip.weight;
						}
						ValidateWeights(input, weights);
						float total = 0f;
						for (int shape = 0; shape < result.Mesh.blendShapeCount; shape++) total += renderer.GetBlendShapeWeight(shape);
						Require(Mathf.Abs(total - 100f) < 0.01f, "方向・位相によらず変形量の合計が100%になること");
						renderer.BakeMesh(baked, false);
						Vector3[] vertices = baked.vertices;
						for (int vertex = 0; vertex < vertices.Length; vertex++)
						{
							Vector3 expected = Vector3.zero;
							for (int direction = 0; direction < weights.Length; direction++) expected += Sample(result.Poses[direction], phase, vertex) * weights[direction];
							float error = Vector3.Distance(vertices[vertex], expected);
							maxError = Mathf.Max(maxError, error);
							Require(error < 0.0002f, $"姿勢の対応に誤差がないこと: model={model}, input={input}, phase={phase}, vertex={vertex}, error={error}");
							Require(result.Bounds.Contains(vertices[vertex]), "補間した頂点が描画範囲に入ること");
						}
					}
				// 他の動作との往復でもメッシュ・パラメーター・姿勢が復元されることを確認します。
				PlayerAnimationState air = new PlayerAnimationState { m_Animation = EPlayerAnimation.SpecialMoveAirAim, m_Version = 1 };
				playback.Evaluate(playback.Render(0, air, catalog, 0d, true, hasBall)); controller.RefreshMesh();
				Require(renderer.sharedMesh != result.Mesh, "Air素材のメッシュへ戻ること");
				playback.Evaluate(playback.Render(0, state, catalog, 0d, true, !hasBall)); controller.RefreshMesh();
				Require(renderer.sharedMesh != result.Mesh, "ボールの所持状態に応じてメッシュが切り替わること");
				playback.SetAimBlendInput(Vector2.right);
				playback.Evaluate(playback.Render(0, state, catalog, 0d, true, hasBall)); controller.RefreshMesh();
				Require(renderer.sharedMesh == result.Mesh && Mathf.Abs(animator.GetFloat(PlayerAimBlendSettings.HorizontalHash) - 1f) < 0.0001f, "通常待機へ戻っても入力を保持すること");
				if (model == 0 && !hasBall) TentacleAimBlendPreview.Write(result, catalog, playback, controller, renderer, baked);
			}
			finally { Object.DestroyImmediate(clone); Object.DestroyImmediate(baked); }
		}
		Directory.CreateDirectory("Logs");
		string log = hasBall ? "TentacleBallAimBlendVerification" : "TentacleAimBlendVerification";
		File.WriteAllText($"Logs/{log}.txt", $"PASSED\nModels={animators.arraySize}\nInputs={inputs.Length}\nPhases=5\nMaxVertexError={maxError:R}\nOriginalClipVertexError={sourceError:R}\nShapes={result.Mesh.blendShapeCount}\n");
	}

	private static Vector3 Sample(Vector3[][] poses, float phase, int vertex)
	{
		float frame = phase * poses.Length;
		int first = Mathf.FloorToInt(frame) % poses.Length;
		return Vector3.Lerp(poses[first][vertex], poses[(first + 1) % poses.Length][vertex], frame - Mathf.Floor(frame));
	}

	private static void ValidateWeights(Vector2 input, float[] weights)
	{
		if (input == Vector2.zero) { Require(weights[0] > 0.99f, "無入力は中央待機になること"); return; }
		if (input.x == 0f)
		{
			int direction = input.y > 0f ? 1 : 2;
			Require(Mathf.Abs(weights[direction] - Mathf.Abs(input.y)) < 0.01f && Mathf.Abs(weights[0] - (1f - Mathf.Abs(input.y))) < 0.01f, "前後入力の強さを反映すること");
		}
		else if (input.y == 0f) Require(weights[input.x < 0f ? 3 : 4] > 0.99f, "左右入力に対応すること");
		else Require(Mathf.Abs(weights[input.y > 0f ? 1 : 2] - 0.5f) < 0.01f && Mathf.Abs(weights[input.x < 0f ? 3 : 4] - 0.5f) < 0.01f, "斜め入力で隣接する2方向を均等に混ぜること");
	}

	private static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}
}
