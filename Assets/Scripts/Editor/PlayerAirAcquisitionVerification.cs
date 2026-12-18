using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 空中取得の実再生と、着地を挟んだ場合の段階・引き寄せ姿勢を検証します。
/// </summary>
public static class PlayerAirAcquisitionVerification
{
	private const BindingFlags m_PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

	[MenuItem("Tools/Animation/Verify Player Air Acquisition")]
	public static void Run()
	{
		Directory.CreateDirectory("Logs");
		try
		{
			PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
			BallAcquisitionAnimationSettings settings = AssetDatabase.LoadAssetAtPath<BallAcquisitionAnimationSettings>("Assets/Animation/BallAcquisitionAnimationSettings.asset");
			Require(settings.IsConfigured && settings.SupportsAirUltra, "両方の取得モーションの長さを取得できること");
			GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
			SerializedObject player = new SerializedObject(prefab.GetComponent<PlayerAnimationController>());
			VerifyPlayback(player.FindProperty("m_Animators"), catalog, false);
			VerifyPlayback(player.FindProperty("m_TentacleAnimators"), catalog, true);
			VerifyStages(catalog, settings);
			File.WriteAllText("Logs/PlayerAirAcquisitionVerification.txt", "PASSED");
			Debug.Log("空中Catch・Ultra Getの再生と、着地前後での段階・所持姿勢を確認しました。");
		}
		catch (Exception exception)
		{
			File.WriteAllText("Logs/PlayerAirAcquisitionVerification.txt", exception.ToString());
			Debug.LogException(exception);
			if (Application.isBatchMode) EditorApplication.Exit(1);
		}
	}

	private static void VerifyPlayback(SerializedProperty animators, PlayerAnimationCatalog catalog, bool tentacle)
	{
		TentacleMeshSettings meshes = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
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
				int layer = animator.GetLayerIndex("Catch Layer");
				TentacleMeshController meshController = clone.GetComponent<TentacleMeshController>();
				SkinnedMeshRenderer renderer = null;
				if (tentacle)
				{
					typeof(TentacleMeshController).GetMethod("Awake", m_PrivateInstance).Invoke(meshController, null);
					renderer = (SkinnedMeshRenderer)typeof(TentacleMeshController).GetField("m_Renderer", m_PrivateInstance).GetValue(meshController);
				}
				PlayerAnimationPlayback playback = new PlayerAnimationPlayback(animator, tentacle);
				foreach (PlayerAnimationDefinition definition in catalog.Animations.Where(item => PlayerAnimationCatalog.IsAirAcquisition(item.Animation)))
				{
					PlayerAnimationState state = new PlayerAnimationState { m_Animation = definition.Animation };
					playback.Evaluate(playback.Render(layer, state, catalog, definition.Duration * 0.5d, true));
					meshController?.RefreshMesh();
					definition.GetBinding(tentacle, false, out string path, out AnimationClip clip);
					if (tentacle && definition.Animation == EPlayerAnimation.CatchAir)
					{
						Require(clip == null && animator.GetLayerWeight(layer) == 0f, "空中Catchでは取得レイヤーの触手を解除すること");
						continue;
					}
					int hash = Animator.StringToHash(path);
					Require(clip != null && animator.GetCurrentAnimatorStateInfo(layer).fullPathHash == hash &&
						animator.GetCurrentAnimatorClipInfo(layer).Any(item => item.clip == clip && item.weight > 0.99f), $"登録した空中素材を再生すること: {path}");
					if (tentacle) Require(meshes.TryGetMesh(hash, out Mesh mesh, out _, out _) && renderer.sharedMesh == mesh &&
						AssetDatabase.GetAssetPath(mesh) == AssetDatabase.GetAssetPath(clip), $"素材に対応する触手メッシュを使用すること: {path}");
				}
			}
			finally { Object.DestroyImmediate(clone); }
		}
	}

	private static void VerifyStages(PlayerAnimationCatalog catalog, BallAcquisitionAnimationSettings settings)
	{
		GameObject actor = new GameObject("空中取得の遷移検証");
		try
		{
			PlayerController player = actor.AddComponent<PlayerController>();
			GravityMover gravity = actor.AddComponent<GravityMover>();
			PlayerAnimationController controller = actor.AddComponent<PlayerAnimationController>();
			typeof(PlayerController).GetField("m_GravityMover", m_PrivateInstance).SetValue(player, gravity);
			typeof(PlayerAnimationController).GetField("m_PlayerController", m_PrivateInstance).SetValue(controller, player);
			typeof(PlayerAnimationController).GetField("m_AnimationCatalog", m_PrivateInstance).SetValue(controller, catalog);
			typeof(PlayerAnimationController).GetField("m_AcquisitionSettings", m_PrivateInstance).SetValue(controller, settings);
			FieldInfo falling = typeof(GravityMover).GetField("m_IsFalling", m_PrivateInstance);
			PlayerAnimationState[] states = (PlayerAnimationState[])typeof(PlayerAnimationController).GetField("m_States", m_PrivateInstance).GetValue(controller);
			FieldInfo serverPose = typeof(PlayerAnimationController).GetField("m_ServerPullPose", m_PrivateInstance);
			MethodInfo advance = typeof(PlayerAnimationController).GetMethod("AdvanceAnimations", m_PrivateInstance);
			int channel = (int)EPlayerAnimationChannel.Acquisition;
			int shotCompleted = 0;
			controller.UltraShotCompleted += () => shotCompleted++;
			foreach (bool airborne in new[] { false, true })
			{
				falling.SetValue(gravity, airborne);
				Require(controller.BeginUltraSet() && controller.AcquisitionPhase == EBallAcquisitionPhase.Set && controller.IsAirAcquisition == airborne,
					"Set開始時の飛行状態で素材を選ぶこと");
				falling.SetValue(gravity, !airborne);
				Finish(EBallAcquisitionPhase.Set);
				Require(controller.AcquisitionPhase == EBallAcquisitionPhase.Charge && controller.IsAirAcquisition == airborne, "Chargeへ同じ版で進むこと");
				controller.SetUltraChargeFull(true);
				Require(controller.AcquisitionPhase == EBallAcquisitionPhase.Lock && controller.IsAirAcquisition == airborne, "満タンで同じ版のLockへ進むこと");
				Finish(EBallAcquisitionPhase.Lock);
				Require(controller.AcquisitionPhase == EBallAcquisitionPhase.Aim && controller.IsAirAcquisition == airborne, "Lockから同じ版のAimへ進むこと");
				Require(controller.BeginUltraShot() && controller.IsAirAcquisition == airborne, "離陸・着地後も開始時と同じ版でShotを再生すること");
				int previous = shotCompleted;
				Finish(EBallAcquisitionPhase.Shot);
				Finish(EBallAcquisitionPhase.Shot);
				Require(shotCompleted == previous + 1, "Shot完了は一度だけ通知すること");
				foreach (EBallAcquisitionPhase phase in new[] { EBallAcquisitionPhase.Running, EBallAcquisitionPhase.Contain, EBallAcquisitionPhase.Catch })
				{
					controller.SampleServerPullPose(phase, Time.timeAsDouble, airborne);
					Require(((PlayerAnimationState)serverPose.GetValue(controller)).m_Animation == PlayerAnimationCatalog.GetAcquisitionAnimation(phase, airborne),
						$"引き寄せのサーバー姿勢が同じ版を使うこと: {phase}");
				}
				controller.PlayAcquisitionStage(EBallAcquisitionPhase.Contain, Time.timeAsDouble, airborne);
				Finish(EBallAcquisitionPhase.Contain);
				Require(controller.AcquisitionPhase == EBallAcquisitionPhase.Catch && controller.IsAirAcquisition == airborne, "Containから同じ版のCatchへ進むこと");
				controller.CancelAcquisitionAnimation();
			}

			void Finish(EBallAcquisitionPhase phase)
			{
				states[channel].m_StartedAt = Time.timeAsDouble - settings.GetDuration(phase, controller.IsAirAcquisition) - 0.01d;
				typeof(PlayerAnimationController).GetMethod("UpdateAnimationNotifications", m_PrivateInstance).Invoke(controller, null);
				advance.Invoke(controller, null);
			}
		}
		finally { Object.DestroyImmediate(actor); }
	}

	private static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}
}
