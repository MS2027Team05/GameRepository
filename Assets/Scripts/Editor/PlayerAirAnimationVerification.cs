using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 空中再発動の状態遷移と、所持・非所持それぞれの身体と触手の再生を検証します。
/// </summary>
public static class PlayerAirAnimationVerification
{
	private const BindingFlags m_PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

	[MenuItem("Tools/Animation/Verify Player Air Animations")]
	public static void Run()
	{
		try
		{
			PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
			Require(catalog != null, "カタログが存在すること");
			Require(catalog.Animations.Select(item => item.Animation).Distinct().Count() == catalog.Animations.Count, "カタログの同期IDが重複しないこと");
			GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
			SerializedObject player = new SerializedObject(prefab.GetComponent<PlayerAnimationController>());
			ValidateAnimators(player.FindProperty("m_Animators"), catalog, false);
			ValidateAnimators(player.FindProperty("m_TentacleAnimators"), catalog, true);
			ValidateTransitions(catalog);
			Debug.Log("AIR_ANIMATION_VERIFICATION_PASSED: 身体2モデル・触手2モデルのAir3動作、触手メッシュ、状態遷移、キャンセル・着地・所持時の分岐を確認しました。");
			WriteResult("PASSED");
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
			WriteResult(exception.ToString());
			if (Application.isBatchMode) EditorApplication.Exit(1);
		}
	}

	private static void ValidateAnimators(SerializedProperty animators, PlayerAnimationCatalog catalog, bool tentacle)
	{
		TentacleMeshSettings meshes = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
		EPlayerAnimation[] animations = { EPlayerAnimation.SpecialMoveAirAim, EPlayerAnimation.SpecialMoveAirStandby, EPlayerAnimation.SpecialMoveAirJump };
		for (int index = 0; index < animators.arraySize; index++)
		{
			Animator source = (Animator)animators.GetArrayElementAtIndex(index).objectReferenceValue;
			GameObject clone = Object.Instantiate(source.gameObject);
			try
			{
				clone.SetActive(true);
				Animator animator = clone.GetComponent<Animator>();
				animator.enabled = true;
				animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
				animator.Rebind();
				animator.Update(0f);
				TentacleMeshController meshController = clone.GetComponent<TentacleMeshController>();
				if (tentacle)
				{
					Require(meshController != null, "触手のメッシュ制御が存在すること");
					typeof(TentacleMeshController).GetMethod("Awake", m_PrivateInstance).Invoke(meshController, null);
				}
				PlayerAnimationPlayback playback = new PlayerAnimationPlayback(animator, tentacle);
				foreach (EPlayerAnimation animation in animations)
				{
					PlayerAnimationDefinition definition = catalog.Get(animation);
					Require(definition != null && definition.Duration > 0f, "Air動作に再生時間があること");
					foreach (bool hasBall in new[] { false, true })
					{
						definition.GetBinding(tentacle, hasBall, out string path, out AnimationClip clip);
						int hash = Animator.StringToHash(path);
						Require(clip != null && animator.HasState(0, hash), "Air動作のステートとクリップが有効であること");
						Require(AssetDatabase.GetAssetPath(clip).Contains(hasBall ? "_Ball_" : "_Air_"), "所持状態に対応するAir素材が設定されていること");
						EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
						foreach (EditorCurveBinding binding in bindings)
							Require(string.IsNullOrEmpty(binding.path) || clone.transform.Find(binding.path) != null,
								$"Air素材の参照先がモデルに存在すること: {clone.name}/{binding.path}");
						PlayerAnimationState state = new PlayerAnimationState { m_Animation = animation, m_Version = 1 };
						SkinnedMeshRenderer renderer = tentacle
							? (SkinnedMeshRenderer)typeof(TentacleMeshController).GetField("m_Renderer", m_PrivateInstance).GetValue(meshController) : null;
						string rendererPath = tentacle ? AnimationUtility.CalculateTransformPath(renderer.transform, clone.transform) : null;
						EditorCurveBinding[] visibility = bindings.Where(binding => binding.path == rendererPath &&
							binding.propertyName == "m_Enabled" && typeof(Renderer).IsAssignableFrom(binding.type)).ToArray();
						foreach (float phase in new[] { 0f, 0.25f, 0.5f, 0.75f })
						{
							playback.Evaluate(playback.Render(0, state, catalog, definition.GetDuration(hasBall) * phase, true, hasBall));
							Require(animator.GetCurrentAnimatorStateInfo(0).fullPathHash == hash &&
								animator.GetCurrentAnimatorClipInfo(0).Any(info => info.clip == clip && info.weight > 0.99f), "対応するAir素材が再生されること");
							if (!tentacle) continue;
							meshController.RefreshMesh();
							Require(meshes.TryGetMesh(hash, out Mesh mesh, out _, out _) && renderer.sharedMesh == mesh &&
								AssetDatabase.GetAssetPath(mesh) == AssetDatabase.GetAssetPath(clip), "素材のAir触手メッシュが適用されること");
							bool visible = visibility.Length == 0 || AnimationUtility.GetEditorCurve(clip, visibility[0]).Evaluate(clip.length * phase) >= 0.5f;
							Require(renderer.enabled == visible, $"Air触手の表示キーが反映されること: {path}, phase={phase}");
						}
					}
				}
			}
			finally
			{
				Object.DestroyImmediate(clone);
			}
		}
	}

	private static void ValidateTransitions(PlayerAnimationCatalog catalog)
	{
		GameObject actor = new GameObject("空中再発動の遷移検証");
		try
		{
			PlayerAnimationController controller = actor.AddComponent<PlayerAnimationController>();
			typeof(PlayerAnimationController).GetField("m_AnimationCatalog", m_PrivateInstance).SetValue(controller, catalog);
			PlayerAnimationState[] states = (PlayerAnimationState[])typeof(PlayerAnimationController).GetField("m_States", m_PrivateInstance).GetValue(controller);
			int channel = (int)EPlayerAnimationChannel.SpecialMove;
			MethodInfo advance = typeof(PlayerAnimationController).GetMethod("AdvanceAnimations", m_PrivateInstance);
			Require(controller.BeginSpecialMoveAim() && states[channel].m_Animation == EPlayerAnimation.SpecialMoveAim, "地上では既存のAimを選ぶこと");
			controller.CancelSpecialMoveAnimation();
			Require(controller.BeginSpecialMoveAim(true) && states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirAim, "空中ではAir Aimを選ぶこと");
			Require(controller.IsSpecialMoveAiming && !controller.IsSpecialMoveAimComplete, "Air Aimの終了前は確定を待つこと");
			states[channel].m_StartedAt = Time.timeAsDouble - catalog.GetDuration(EPlayerAnimation.SpecialMoveAirAim) - 0.01d;
			Require(controller.IsSpecialMoveAimComplete, "Air Aim自身の長さで終了を判定すること");
			advance.Invoke(controller, null);
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirStandby && controller.IsSpecialMoveAiming, "Air AimからAir Standbyへ移行すること");
			controller.PlaySpecialMoveAirJump();
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirJump, "再発動でAir Jumpを選ぶこと");
			states[channel].m_StartedAt = Time.timeAsDouble - catalog.GetDuration(EPlayerAnimation.SpecialMoveAirJump) - 0.01d;
			advance.Invoke(controller, null);
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveFall, "Air Jumpの終了後に既存Fallへ戻ること");
			controller.PlaySpecialMoveAirJump();
			controller.PlaySpecialMoveLanding();
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMovePassive, "Air Jump中の着地を優先すること");
			controller.CancelSpecialMoveAnimation();
			Require(states[channel].m_Animation == EPlayerAnimation.None, "Air動作もキャンセルできること");
			typeof(PlayerAnimationController).GetField("m_BallCarrier", m_PrivateInstance).SetValue(controller, new HeldBallCarrier());
			Require(controller.BeginSpecialMoveAim(true) && states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirAim, "所持中も空中用の構えを選ぶこと");
			states[channel].m_StartedAt = Time.timeAsDouble - catalog.Get(EPlayerAnimation.SpecialMoveAirAim).GetDuration(true) - 0.01d;
			advance.Invoke(controller, null);
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirStandby, "所持中も空中待機へ移行すること");
			controller.PlaySpecialMoveAirJump();
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirJump, "所持中も空中再発動を選ぶこと");
			states[channel].m_StartedAt = Time.timeAsDouble - catalog.Get(EPlayerAnimation.SpecialMoveAirJump).GetDuration(true) - 0.01d;
			advance.Invoke(controller, null);
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveFall, "所持中の空中再発動は既存Fallへ戻ること");
		}
		finally
		{
			Object.DestroyImmediate(actor);
		}
	}

	private sealed class HeldBallCarrier : IBallCarrier
	{
		public bool HasBall => true;
		public bool IsPassCharging => false;
		public float PassChargeRatio => 0f;
		public bool IsPassChargeFull => false;
		public void ForceReleaseBall() { }
		public void Shoot(Vector3 direction) { }
		public void ShootAt(Vector3 targetPoint, Vector3 fallbackDirection) { }
		public void BeginPassCharge() { }
		public void UpdatePassCharge(float deltaTime) { }
		public void CancelPassCharge() { }
		public void ShootHoming(GameObject targetObject, ELockOnTargetType targetType) { }
	}

	private static void WriteResult(string result)
	{
		System.IO.Directory.CreateDirectory("Logs");
		System.IO.File.WriteAllText("Logs/CodexAirAnimationVerificationResult.txt", result);
	}

	private static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}
}
