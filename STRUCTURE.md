# ディレクトリ構造 (STRUCTURE.md)

本プロジェクトのディレクトリ構成および各階層・主要エントリーポイントの責務を定義します。

## 全体アーキテクチャ・主要フロー

### 1. 試合進行・リスタート・得点演出
- **エントリーポイント**: `Game/MatchManager` がサーバー権限で試合状態 (`Waiting` / `PreparingRestart` / `OpeningCutscene` / `Countdown` / `Playing` / `GoalCelebration` / `GoalReplay` / `Finished`)・制限時間・チーム得点・全端末のシーン読込完了待機およびデバッグ用時間/燃料無制限設定を統括します。
- **ローディング同期とオープニングカットシーン**: `UI/MatchLoadingOverlayController` (演出表示は `UI/LoadingOverlayVisualController` に分離) が `LobbyScene` からの遷移開始時にシーンを跨いでローディング進捗と待機幕を維持し、ローカル読込完了後は他プレイヤー待機文言へ切り替えたうえで全端末の読込完了・初期配置完了まで待機します。その後 `Opening/OpeningCutscenePlayer` が `SceneTransitionEffect` のワイプ解除とともにプレイヤー視点 (Display 1) および観戦視点 (Display 1/2) で `Unity Splines` ベースのカメラ演出を再生した後に `Countdown` へ移行します。
- **スポーンとリスタート**: `Network/PlayerSpawner` が陣営別・配置番号別の自陣ゴール付近/中央付近スポーン地点 (`RedGoalSpawn` / `RedCenterSpawn` / `BlueGoalSpawn` / `BlueCenterSpawn`) を保持し、初期配置は両チーム自陣ゴール付近、得点後は得点側を自陣ゴール付近・失点側を中央付近へ `PlayerController.PrepareForRestart` で再配置します。Owner 側は `PlayerController.Respawn` による姿勢・カメラ・アニメーション初期化に加えて `IPlayerResource.ResetToFull` で燃料を100%へ戻し、完了応答後に `Countdown` へ遷移します。
- **得点演出とHUD**: `MatchManager.TryAddGoalScore` で得点確定後に全端末へ通知し、各端末の `GoalController` が配置済み ParticleSystem を再生します。全端末での粒子消滅完了を受けて次フェーズへ移行し、`UI/MatchHudController` が同期状態に応じた得点メッセージやカウントダウンを表示します。

### 2. ゴールリプレイ・戦績・統計
- **リプレイ記録・再生**: `Game/Replay/ReplayRecorder` がクライアント側リングバッファへプレイヤーの座標・アニメーションスナップショットおよびボール (`BallController.VisualTransform`) の座標・状態を記録し、`MatchManager` の設定 (`AfterEveryGoal` / `AfterMatchBestGoal` / `Both`) に応じて `ReplayPlayer` が表示専用アクター (`LobbyPlayerDisplay` と `ReplayPlayerAnimationDriver`、身体/触手 `Animator` および `PlayerAnimationPlayback` 再利用) とゴールカメラ視点で再生します。ベストゴール評価は `IGoalHighlightEvaluator` に分離しています。
- **行動統計・表彰・ログ**: `Game/Stats/MatchStatsTracker` がクライアント・サーバー双方の行動記録を集約し、`MatchAwardEvaluator` が個人表彰を選出して `SessionPlayerDataStore` 経由で `ResultUIController` へ引き継ぎます。展示用累計統計は `ExhibitionStatsStore`、1試合ごとの詳細統計は `MatchDebugStatsStore` がそれぞれ永続化します。
- **ロビー復帰**: `ResultUIController` から `LobbyScene` へ戻る際は通信を維持したまま `SessionPlayerDataStore.ResetAllReadyStates()` とシーン同期遷移を実行し、`TitleScene` へ戻る場合のみ切断します。

### 3. ボール制御・所持追従・場外/埋まり復帰
- **状態管理・物理**: `Ball/BallController` が所持・奪取・投球・パス判定をサーバー権限で管理し、物理挙動を `BallPhysicsController` 系へ委譲します。
- **描画階層の追従**: `BallHoldAttachment` が描画専用階層 (`VisualRoot`) のみを `PlayerBallCarrier.BallHoldPoint` (表示中の男女モデルに応じたジョイント) へ付け替え・復元し、物理・通信用本体は `BallController` がサーバー側 `LateUpdate` で追従させます。
- **場外/埋まり復帰**: `BallOutOfBoundsRespawner` が未所持・非引き寄せ中のボールについて、サーバー側で場外および球中心のSurface内部への侵入を検知します。最後に正常と確認した場内位置の近傍Groundを探索し、安全な配置先へ `BallController.RespawnAtPosition()` で復帰させます。初期位置も安全性を確認し、配置先がなければ再試行します。
- **Surface内部判定**: `BallSurfaceSource` が有効なSurfaceを管理してBoundsで候補を絞り、`BallSurfaceMeshData` が閉じたMeshの内外を判定します。判定不能な位置は正常位置として記録しません。
- **Surface遷移**: `BallSurfaceSimulation.FlatSmooth` がConvex Edge付近でSmooth Normalを幾何法線へ補間し、FaceとConvex進入時のボール中心位置の基準を統一します。

### 4. 電撃VFX・カラー連携
- **共通基底とリソース**: `Assets/VFX/Lightning/VFXScripts/ALightningBolt` が共通マテリアル (`Resources/Lightning/`) の読込、線描画プールと差し替え Prefab 再生の切り替え、および所有者からの色同期を担当します。派生クラスは形状・接触検知・移動軌跡などの発生ロジックを担当します。
- **色連動**: `PlayerAppearance.TryGetEffectColor` / `EffectColorChanged` が `EEffectColorSource` (選択色またはチーム色) に応じた色とパレット種別を提供し、ボール所持時は `BallHoldAttachment` が描画配下の電撃へ所有者を明示します。
- **箱表面の電撃**: `CubeSurfaceLightningBolt` がローカル座標で定義した箱の表面を這う線を描画し、`CubeSurfaceLightningPath` が面上の移動と辺での方向変換を担当します。面の境界を描画頂点に追加し、各線分を同一面上に収めます。
- **自プレイヤーの回復演出**: `PlayerResourceController` が回復状態と表示設定を通知し、`PlayerRecoveryEffectController` が直接登録された急速回復用・パス回復用の `ALightningBolt` コンポーネントを有効・無効に切り替えます。未指定の側はデバッグ稲妻を表示し、パス回復の表示時間は回復演出側で管理します。同じ電流を両方に登録した場合は、どちらかの表示条件が成立している間だけ有効にします。

---

## ディレクトリ構成

```text
GameRepository/
├── .agents/                         # AIエージェント設定およびカスタムスキル格納
│   └── skills/                      # Unity公式AIエージェントSkills
├── Assets/
│   ├── Animation/                   # キャラクター・ボール・デバイスのAnimatorController格納
│   ├── Audios/                      # 音声リソース格納 (AI学習対象外)
│   ├── Effect/                      # エフェクト用プレハブ格納
│   ├── Fonts/                       # フォントリソース格納 (AI学習対象外)
│   ├── haikei/                      # 背景モデル・マテリアル・テクスチャ・Prefab格納
│   ├── Materials/                   # マテリアル・シェーダー関連格納
│   │   ├── Ball/                    # ボール描画用マテリアル (通常・透過X-Ray等)
│   │   └── Player/                  # プレイヤー・デバイス用マテリアル格納
│   ├── Meshes/                      # 3Dモデル・メッシュデータ格納 (AI学習対象外)
│   │   └── Material/Models/         # キャラクター・ボール・デバイス3Dモデル(FBX) (AI学習対象外)
│   ├── Plugins/                     # 外部プラグインライブラリ格納 (DOTween等)
│   ├── Prefabs/                     # ゲーム内プレハブ格納
│   ├── Resources/                   # 動的読み込み用アセット格納
│   ├── Scenes/                      # 各画面・遷移用シーン格納
│   ├── Scripts/                     # プロジェクト固有のC#スクリプト
│   │   ├── Sound/                   # 汎用サウンド制御
│   │   │   ├── Core/                # 再生・個別操作管理
│   │   │   │   └── SoundManager.cs  # [EntryPoint] 音声再生統括
│   │   │   ├── Data/                # 音源・カテゴリ・空間音響設定
│   │   │   ├── Playback/            # BGM・SE再生・音源プール
│   │   │   ├── Spatial/             # 空間音響・遮蔽制御
│   │   │   ├── Mixer/               # 端末別音量管理
│   │   │   └── Editor/              # Inspector・音声デバッグ
│   │   ├── Ball/                    # ボール制御・物理・Surface・UI・場外/埋まり復帰
│   │   │   ├── BallController.cs            # [EntryPoint] ボール所持・奪取・シュート・復帰統括
│   │   │   ├── BallController.ThrowRelease.cs # 手離れ姿勢・射出位置と描画の引き渡し
│   │   │   ├── BallController.ThrowFlight.cs  # Clientの飛翔予測・正式座標への合流管理
│   │   │   ├── BallHoldAttachment.cs        # 描画専用階層(VisualRoot)の所持ジョイント付け替え・復元
│   │   │   ├── BallVisualScaleController.cs # ボール未所持/所持/引き寄せ時のVisualRootスケール補間制御
│   │   │   ├── BallOutOfBoundsRespawner.cs  # 場外/埋まり検知・安全な復帰位置の探索・初期位置復帰
│   │   │   ├── Physics/                     # Free Flight・Homing・Surface物理制御
│   │   │   │   ├── BallPhysicsController.cs # [EntryPoint] ボール物理状態統括 (Air/Collision/Homing/Surface・障害物判定・診断)
│   │   │   │   ├── BallBounce.cs            # ボールの跳ね返り挙動制御
│   │   │   │   ├── BallFlightPrediction.cs  # 表示用の短時間飛翔軌道・壁反射予測
│   │   │   │   └── Attraction/              # 疑似重力・Surface探索 (BallSurfaceGravity/Search)
│   │   │   ├── Surface/                     # BallSurfaceのMesh解析・曲面上移動シミュレーション
│   │   │   │   ├── BallSurfaceSource.cs     # [EntryPoint] Surfaceデータ構築・World座標の内外判定
│   │   │   │   ├── BallSurfaceMeshData.cs   # MeshのTopology解析・閉じたMeshの内外判定
│   │   │   │   └── BallSurfaceSimulation.cs # Surface Physics進行処理 (Simulation/配下に初期化・形状別遷移・World状態を分割)
│   │   │   ├── UI/
│   │   │   │   ├── BallScreenIndicator.cs   # 画面内・画面外インジケーターUI制御
│   │   │   │   └── BallSpectatorHighlight.cs# 観戦時の最小視認スケール維持・強調制御
│   │   │   └── Debug/
│   │   │       └── BallDebugRespawner.cs    # ボール位置リセット用デバッグ機能
│   │   ├── Game/                    # 試合進行・ゴール判定・リプレイ・統計・観戦
│   │   │   ├── MatchManager.cs              # [EntryPoint] 試合状態・制限時間・得点・遷移演出のサーバー管理
│   │   │   ├── GoalController.cs            # ゴール構造管理・得点判定委譲・ゴール演出再生制御
│   │   │   ├── GoalArea.cs                  # ゴール判定コライダー検知・GoalControllerへの通知
│   │   │   ├── GameSoundBank.cs             # ゲームイベントと音声設定の対応管理
│   │   │   ├── MatchSoundController.cs      # [EntryPoint] 試合音声制御
│   │   │   ├── SceneMusicController.cs      # [EntryPoint] シーン別BGM制御
│   │   │   ├── Opening/                     # 試合開始時オープニングカットシーン演出
│   │   │   │   ├── OpeningCutsceneData.cs   # Splineカメラパス・区間注視オーバーライド・点対称反転評価定義
│   │   │   │   └── OpeningCutscenePlayer.cs # [EntryPoint] Display 1/2カメラカットシーン再生・HUD退避/復帰制御
│   │   │   ├── Replay/                      # ゴールリプレイ記録・評価・表示専用再生
│   │   │   │   ├── GoalHighlightEvaluation.cs # ハイライト評価コンテキスト・IGoalHighlightEvaluator定義
│   │   │   │   ├── ReplayFrameData.cs       # リプレイフレーム・アニメーションスナップショット・クリップデータ構造体
│   │   │   │   ├── ReplayPlayerAnimationDriver.cs # 表示専用アクターの身体・触手Animatorと触手メッシュへのスナップショット適用
│   │   │   │   ├── ReplayRecorder.cs        # [EntryPoint] クライアント側リングバッファ記録・クリップ切り出し
│   │   │   │   └── ReplayPlayer.cs          # [EntryPoint] 表示専用アクター制御・ゴールカメラ再生・復帰
│   │   │   ├── Stats/                       # 行動統計・個人表彰・ログ永続化
│   │   │   │   ├── MatchAwardData.cs        # 統計・称号・同期ペイロード定義
│   │   │   │   ├── MatchAwardEvaluator.cs   # 個人表彰(最大3個)の選出・ラベル整形
│   │   │   │   ├── ExhibitionStatsStore.cs  # 展示用累計統計・選択累計のJSON永続化
│   │   │   │   ├── MatchDebugStatsStore.cs  # 試合別デバッグ統計のJSON出力
│   │   │   │   └── MatchStatsTracker.cs     # [EntryPoint] クライアント/サーバー行動集計・確定処理
│   │   │   └── Spectator/                   # 観戦カメラ・中継テロップ・実況制御
│   │   │       ├── SpectatorCameraDirector.cs # [EntryPoint] 定点・追従・ゴール前カメラの自動切替・滑らか補間遷移
│   │   │       ├── SpectatorOverlayUIController.cs # 観戦中継テロップ表示制御
│   │   │       └── Commentary/              # 観戦カメラ向けスポーツ実況検知・調停・字幕UI
│   │   │           ├── SpectatorCommentaryData.cs # 実況イベント種別・同期ペイロード・ゴール詳細定義
│   │   │           ├── SpectatorCommentaryCatalog.cs # イベント別実況文言テンプレート・優先度・クールダウン管理ScriptableObject
│   │   │           ├── SpectatorCommentaryRelay.cs # サーバー側の試合・ボール・電撃状況検知とRPC配信中継
│   │   │           ├── SpectatorCommentaryController.cs # 観戦端末の優先度調停・重複回避ランダム選出・テキスト整形
│   │   │           └── SpectatorCommentaryUIController.cs # 観戦字幕パネルのタイプライター文字起こし・フェード制御
│   │   ├── Editor/                  # エディタ拡張・ステージ配置/メニュー構築ツール
│   │   │   ├── SetupResultAndStaffMenu.cs   # [EntryPoint] スタッフメニュー・ResultScene生成ツール
│   │   │   ├── SpectatorCommentarySetupEditor.cs # 観戦実況カタログ生成・シーン字幕UIセットアップツール
│   │   │   ├── StageObjectBilateralPlacerEditor.cs
│   │   │   ├── StagePrefabReplacerWindow.cs # [EntryPoint] Model PrefabからPrefab Variantへの一括置換
│   │   │   ├── StageRailPatternSwitcherEditor.cs
│   │   │   ├── StageRailRingBuilderEditor.cs
│   │   │   └── StageSymmetricSynchronizerEditor.cs
│   │   ├── Network/                 # 通信接続・ロビー・スポーン・セッション管理
│   │   │   ├── NetworkConnectManager.cs     # [EntryPoint] 接続初期化・起動制御
│   │   │   ├── NetworkConnectionApprovalHandler.cs # 許可シーン(Title/Lobby)限定接続承認・試合中途中参加拒否
│   │   │   ├── ClientNetworkTransform.cs    # Owner権限でのTransform同期
│   │   │   ├── LobbyManager.cs              # [EntryPoint] ロビー通信同期・ゲーム開始制御
│   │   │   ├── LobbyTeamSelectPanelController.cs # 途中参加・未所属時・席替え用チーム/観戦選択UI制御
│   │   │   ├── LobbyUIController.cs         # ロビーUI表示・ロール別パネル制御
│   │   │   ├── LobbyAppearancePickerUI.cs   # ロビー内ローカルプレイヤー追従型のモデル種別選択UI制御
│   │   │   ├── LobbyPlayerNameOverlayUI.cs  # ロビー最大4名の2Dネームプレート・準備状態表示(自スロットReady操作集約)・座標追従制御
│   │   │   ├── LobbyCharacterDisplayManager.cs # ロビー内3Dモデル表示・台座同期
│   │   │   ├── LobbyPlayerDisplay.cs        # 表示特化キャラクター外見・頭上ネーム・リプレイアニメ制御
│   │   │   ├── LobbyPlayerData.cs           # ロビー参加プレイヤー同期データ構造体
│   │   │   ├── LocalPlayerProfilePreferences.cs # 端末別設定(キャラ・色・チーム・IP・感度・FPS上限)永続化
│   │   │   ├── SessionPlayerDataStore.cs    # ロビー設定・試合結果/個人表彰のシーン間引継ぎ管理
│   │   │   ├── PlayerSpawner.cs             # [EntryPoint] 陣営別プレイヤースポーン・リスタート統括
│   │   │   ├── SpectatorDisplayManager.cs   # Display 1/2 観戦カメラ・UI出力統括
│   │   │   ├── TitleOverlayController.cs    # [EntryPoint] タイトル画面演出・個別開始制御
│   │   │   ├── StaffInspectionMenuController.cs # [EntryPoint] F1管理・診断・統計ページ・インゲーム操作
│   │   │   ├── GameSessionResetCoordinator.cs # [EntryPoint] 終了時オブジェクト破棄・セッション初期化
│   │   │   ├── TutorialManager.cs           # [EntryPoint] チュートリアル進捗監視・同期遷移
│   │   │   ├── NetworkSceneTimeoutController.cs # ネットワークシーン遷移時のLoadSceneTimeOut動的切替・復元
│   │   │   └── NetworkConnectSample.cs      # 接続テスト用サンプルUI
│   │   ├── Shader/                  # シェーダー連携・描画制御 (PlayerOutline/PlayerSilhouette/ToolSilhouette/ShaderPrewarmController)
│   │   ├── Stage/                   # ステージ・地形・ギミック管理
│   │   │   ├── StageSymmetricSynchronizer.cs # [EntryPoint] ステージ点対称同期設定
│   │   │   ├── StageRailRingBuilder.cs      # [EntryPoint] 外周レール・往復キューブ・足場一括生成
│   │   │   ├── StageRailPatternSwitcher.cs  # 外周レールx足場パターン切替・マルチ同期
│   │   │   ├── StageShuttleBlock.cs         # レール区間往復ブロック制御
│   │   │   └── StageObjectBilateralPlacer.cs# 等間隔両端配置コンポーネント
│   │   ├── Player/                  # プレイヤー制御・入力・物理・外見・リソース
│   │   │   ├── PlayerController.cs          # [EntryPoint] プレイヤー状態統括・アクション調停・RPC窓口
│   │   │   ├── Interfaces/                  # モジュール間インターフェース群 (IAimAssist, IAimGuide, IBallCarrier, ICameraEffect, IElectricAction, IGravityMover, IGroundDetector, ILockOnProvider, IMovingSurface, IPlayerResource, IPlayerRespawnHandler, IStunnable, ISurfaceMover)
│   │   │   ├── PlayerNetworkProfile.cs      # プレイヤープロファイル同期
│   │   │   ├── PlayerAppearance.cs          # 外見(性別モデル・12色・チーム色・電流色ソース)管理
│   │   │   ├── PlayerAppearanceCatalog.cs   # 外見マテリアル・プレビュー色・共通発光管理ScriptableObject
│   │   │   ├── PlayerEmissionController.cs  # MaterialPropertyBlockによるプレイヤー共通発光制御
│   │   │   ├── EEffectColorSource.cs        # 電流色取得元(選択色/チーム色)Enum
│   │   │   ├── PlayerNamePlate.cs           # 頭上3Dネームプレート・敵味方表示制御
│   │   │   ├── PlayerInputReceiver.cs       # InputSystem入力・視点操作(マウス/PAD感度)・カーソル管理
│   │   │   ├── PlayerCameraEffect.cs        # 三人称カメラ旋回(法線追従)・FOV・シェイク・視点リセット
│   │   │   ├── GravityMover.cs              # 等速直線移動・空中ホバリング・着地衝突
│   │   │   ├── PlayerSurfaceMover.cs        # 地上/曲面歩行・運動量転送・姿勢回転
│   │   │   ├── PlayerGroundDetector.cs      # 接地検知・法線計測
│   │   │   ├── PlayerAimAssist.cs           # ゲームパッド用エイムアシスト(入力減衰・緩やかな追従補正)
│   │   │   ├── PlayerAimGuide.cs            # 常時レティクル・地上予備浮上・着地点追跡
│   │   │   ├── LandingMarkerEffect.cs       # 着地予測マーカー演出
│   │   │   ├── LockOnManager.cs             # 優先度付きロックオン検索・捕捉
│   │   │   ├── PlayerBallCarrier.cs         # ボール所持・男女別ジョイント提供・パス/シュート
│   │   │   ├── PlayerBallCarrier.Throw.cs   # 通常投球の事前予約・取得/投球番号照合・成否通知
│   │   │   ├── ElectricAction.cs            # 電撃チャージ・発射・奪取/スタン命中処理
│   │   │   ├── PlayerChargeProgress.cs      # 電撃・追尾パス共通の円形チャージ進捗UI表示
│   │   │   ├── PlayerResourceController.cs  # [EntryPoint] Owner側リソース消費・回復・パスボーナス・100%リセット
│   │   │   ├── PlayerRecoveryEffectController.cs # 回復・パスボーナスVFX再生および同期
│   │   │   ├── PlayerAnimationController.cs # Animator状態切替・移動状態同期
│   │   │   ├── PlayerAnimationController.ThrowRelease.cs # 手離れ姿勢の一時評価・再生姿勢の復元
│   │   │   ├── PlayerOutOfBoundsRespawner.cs# [EntryPoint] 範囲外検知・復帰要求
│   │   │   └── PlayerEdgeDiagnostics.cs     # 接地境界脱落時の診断HUD描画
│   │   ├── Tutorial/                # チュートリアルNPC・スコープ隔離制御
│   │   │   ├── TutorialScope.cs             # 担当プレイヤー別NGO可視性制御・相互干渉防止ヘルパー
│   │   │   ├── TutorialNpcController.cs     # [EntryPoint] チュートリアルNPC外部窓口・状態/スタン管理・イベント通知
│   │   │   ├── TutorialNpcBallAction.cs     # 敵NPC電撃奪取・味方NPC追尾パス返球の実行制御
│   │   │   ├── TutorialNpcProfilePreset.cs  # NPC役割・表示名・外見設定ScriptableObject
│   │   │   └── ETutorialNpcRole.cs          # NPC役割(Enemy/Ally)Enum
│   │   └── UI/                      # 汎用・画面別UI制御
│   │       ├── GameSceneUIManager.cs        # [EntryPoint] ローカルPlayerへのHUD接続および観戦/リプレイ/カットシーン別表示制御
│   │       ├── UIInputReceiver.cs           # UI系統入力検知・InputAction分離
│   │       ├── UIFocusGlowOutline.cs        # 汎用UIフォーカス発光枠線制御
│   │       ├── UIFocusGlowOutlineMeshEffect.cs # 単色発光枠線用メッシュ拡張・UV供給エフェクト
│   │       ├── PlayerResourceGaugeUI.cs     # リソースゲージ表示更新
│   │       ├── PlayerActionHelpUI.cs        # 入力デバイス(マウス/PAD)連動の右下操作補助UI制御
│   │       ├── PlayerWorldTargetUI.cs       # ボール・ゴール・味方プレイヤーの画面上補助マーカーUI制御
│   │       ├── TargetMarkerAlphaCalculator.cs # ターゲット補助マーカーのスクリーン投影・滑らか透明度計算ヘルパー
│   │       ├── PlayerUIResolutionManager.cs # 画面解像度比率に応じたプレイヤーUIスケール調整
│   │       ├── InGamePauseMenuController.cs # [EntryPoint] Escメニュー・設定連携・ロビー復帰
│   │       ├── MatchHudController.cs        # 試合時間・得点・状態メッセージ表示
│   │       ├── BallStolenAlertBannerUI.cs   # ボール引き剥がし時の被奪取側チームHUD警告バナー制御
│   │       ├── ResultAwardItemUI.cs         # リザルト個人表彰1項目表示
│   │       ├── ResultUIController.cs        # [EntryPoint] リザルト画面制御・外見/表彰表示・復帰制御
│   │       ├── SettingsPanelController.cs   # 設定画面(感度・音量・FPS上限・描画設定)制御
│   │       ├── FrameRateLimitApplier.cs     # 起動時・設定変更時のFPS上限(60/144/無制限)適用
│   │       ├── LoadingOverlayVisualController.cs # ローディング文字ウェーブ演出・文言切替・プログレスバー表示制御
│   │       ├── MatchLoadingOverlayController.cs # Lobby->Game間の共通ロード待機幕・他プレイヤー待機切替・カット間ワイプ連携制御
│   │       └── SceneTransitionEffect.cs     # 画面トランジション演出制御
│   ├── Settings/                    # プロジェクト設定・URP描画設定
│   ├── Shader/                      # カスタムシェーダー格納 (アウトライン・遮蔽シルエット等)
│   ├── SkySeries Freebie/           # Skybox背景アセット格納
│   ├── TextMesh Pro/                # TextMesh Pro関連リソース
│   ├── Textures/                    # テクスチャ・スプライト格納 (AI学習対象外)
│   └── VFX/                         # VFX関連リソース
│       └── Lightning/
│           ├── Resources/Lightning/ # 全電撃共通マテリアル格納
│           └── VFXScripts/          # ALightningBolt基底・派生電撃・Prefab色/再生連携スクリプト群
├── Tools/                           # 開発・展示運用・ネットワーク支援ツール
│   └── Firewall/                    # 展示用ファイアウォールポート開放・解除バッチ
├── docs/                            # 企画書・仕様書等の設計ドキュメント格納
├── AGENTS.md                        # AI用ルール・規約定義
└── STRUCTURE.md                     # 本ドキュメント
```

## プレイヤー共通の発光設定

- `Assets/Scripts/Player/`の外見制御は、共有カタログ`PlayerAppearanceCatalog`で共通発光強度とチーム別・チーム未確定時の発光色を管理する。値と有効化はInspectorで設定する。
- `PlayerAppearance`が外見・所属チームの変更時に発光を再適用し、Play中はカタログの設定変更通知も購読する。
- 描画への上書きと解除は`PlayerEmissionController`へ分離する。既存の本体・チームカラーRendererの先頭スロットだけを`MaterialPropertyBlock`で調整し、Emissionが有効かつEmission Mapが設定されたマテリアルを対象にする。元のマテリアルアセットと追加のアウトライン用スロットは変更しない。
- 共通設定の無効化やコンポーネントの無効化・破棄時には、保存したスロット別プロパティを復元する。Bloomの設定はこの制御に含まない。

### 特殊移動アニメーションの連携

- `Assets/Scripts/Player/PlayerController.cs`が移動ボタンの押下・解放予約・移動成立・着地を扱う。Aim途中の解放はAim完了まで保留する。地上ではInspectorに設定された高さ・時間で予備浮上し、浮上完了時にJumpを打ち切って、浮上完了位置からの飛行とFallを開始する。浮上中に中断した場合は飛行を開始しない。
- `Assets/Scripts/Player/PlayerAnimationController.cs`と部分クラス`PlayerAnimationController.SpecialMove.cs`が通常移動と特殊移動の表示を分担する。特殊移動の段階・開始時刻・更新番号をOwnerから同期し、男女それぞれのプレイヤー・テンタクル用Animatorを配列で保持し、表示中モデルの同名動作を同時に開始する。モデル切り替え時は同期済みの段階と経過時間を再適用する。
- `Assets/Animation/`のプレイヤー・テンタクル用Animatorが再生終了による遷移を管理する。Aim後はStandbyをループし、Jump後はプレイヤーがFall、テンタクルがIdleとなる。プレイヤーのLanding終了後は移動・ボール所持状態で通常状態に戻る。予備浮上の高さ・時間とカメラ補正は`PlayerAimGuide`が担当し、`IAimGuide.StartGroundTakeoff(Action)`の完了通知を飛行・Fallへの切り替え基準にする。

### 投球アニメーションと手離れ発射

- `PlayerController.Throw`が解放時の照準・追尾対象と未発射の要求を保持する。Clientの通常投球はアニメーション開始時に`PlayerBallCarrier.Throw`へ事前予約し、Host本人の通常投球・追尾パスは従来どおり手離れ通知で発射を要求する。
- `PlayerBallCarrier.Throw`がHost上で予定時刻・取得番号・投球番号を管理し、古い予約や所持/行動状態が不適切な要求を拒否する。射出の成否をOwnerへ通知し、正常射出とキャンセルを区別する。正式な射出と物理演算はHostが担当する。
- `PlayerAnimationController`の投球部分クラスが、専用の`Throw Layer`で構えと投球を再生する。段階・開始時刻・更新番号をOwnerから同期し、男女切り替えにも現在の再生位置を反映する。終了時はレイヤーの重みを戻して、その時点の移動用アニメーションへ復帰する。
- `PlayerAnimationCatalog`の通知フレームを手離れの基準とし、`PlayerAnimationController.ThrowRelease`が射出位置取得のために通知姿勢を一時評価し、評価後に再生姿勢を復元する。
- `BallController.ThrowRelease`が手離れ姿勢とHostの射出位置への描画引き渡しを担当し、`BallController.ThrowFlight`と`BallFlightPrediction`がClientの通常投球の短時間飛翔・壁反射を予測して正式座標へ合流させる。予測は`VisualRoot`のみに適用し、既存の衝突マスク・反射係数を再利用する。所持・衝突判定・得点の正本はHostに維持する。
- 投球中の体の向きは`IPlayerFacingSource`で移動方向から分離する。`PlayerController`が構え中のカメラ回転と解放時に固定した回転を提供し、`PlayerSurfaceMover`が接地面に沿う向き、`GravityMover`が空中の向きを適用する。回転は既存のプレイヤーTransform同期で他端末へ伝わる。
- `PlayerController`の向き提供部分クラスが投球と特殊移動の構えを共通管理する。特殊移動はAim・Standby中にカメラ回転へ追従し、解放後のAim完了待ちは解放時の回転を保持する。移動開始・中断時は行動による向きの指定を解除する。
- 通常移動は`IsMoving`と`HasBall`からIdle・Idle_Ball・Run・Run_Ballの4状態を選択する。走行中の所持変更、着地完了、男女モデルの切り替えでも同じ判定を用いる。

### 復帰モーションと行動制限

- PlayerAnimationControllerの復帰部分クラスが、Respawnの開始時刻と更新番号をOwnerから同期し、再生完了後にIdleへ戻す。途中参加・男女切り替えには経過時間を反映し、復帰前の投球・特殊移動による上書きを防ぐ。
- PlayerControllerの復帰部分クラスが、試合進行の許可と復帰モーション中の制限を組み合わせてCanPerformActionsを提供する。入力・移動・投球・特殊移動を制限し、完了時も試合側の禁止を維持する。

### ボール取得と引き寄せの表示

- PlayerAnimationControllerの取得部分クラスが取得専用レイヤーを制御する。通常取得は置きボールのLift_Upと飛来球のCatchに分かれ、受け手が空中ならCatch_Airを使う。Ultra GetはSet→Charge→Lock→Aim→Shot→Running→Contain→Catchの段階と開始時刻をOwnerから同期する。
- 地上のSet・Charge・Aim・Runningは、特殊移動と共有する方向入力の同期を使い、中央と前後左右の姿勢を同じ再生位置で補間する。登録入口は `Tools > Animation > Build Player Acquisition Blend`。身体は方向素材を参照し、触手は段階ごとの共通メッシュにベイクして中央素材の表示キーを引き継ぐ。
- ElectricActionの取得部分クラスはShot完了後に対象と空中版の選択をサーバーへ送る。PlayerBallCarrierの取得部分クラスは、チャージ開始時に選ばれた版を引き寄せ予約と一緒に保持し、着地を挟んでも同じ版のRunning・Contain・Catchを通知する。中断済みの要求は従来どおり要求番号で拒否する。
- BallControllerの取得部分クラスは、BallAcquisitionAnimationSettingsから引き寄せ距離と選択中のContainの長さを取得する。Containの長さに残り移動を合わせ、同じ版のCatch姿勢を評価してから所持を確定する。引き寄せ中の描画は同期した開始時刻から補正し、所持・得点・物理の正本はサーバーに維持する。
- `Tools > Animation > Setup Player Ball Animations` で所持時の方向待機・空中再発動と、空中取得を登録する。`Tools > Animation > Verify Player Air Acquisition` は両モデルの取得レイヤーと、離陸・着地を挟んでも版を維持する再生段階を検証する。

### 触手の変形メッシュ表示

- `PlayerAppearance.ApplyCharacterModel` が表示中の男女モデルを切り替える際、プレイヤーごとに1つの `Movement_Tentacl` をそのモデルの `Rig:Loot_jnt` へ付け替える。ローカル座標と触手Animatorの再生状態を保つ。
- プレイヤー配下の触手は、TentacleMeshController.RefreshMesh()がAnimatorの評価後に再生ステートに対応するメッシュと描画範囲を適用する。男女共通のScriptableObjectで対応表を管理し、特殊移動の自動遷移と取得専用レイヤーの両方に追従する。
- メッシュ変更時は各レイヤーの再生位置と重みを復元してBlendShapeの参照を再登録する。空中動作では登録時にFBXから取り出した表示キーを同じ再生位置で評価する。対応する動きがないIdle時は触手を非表示にする。

### スタンの表示同期

- PlayerAnimationControllerのスタン部分クラスは、Ownerの実際のスタン状態から開始時刻と解除を同期し、スタン専用レイヤーでループ再生する。通常移動・投球・取得より優先し、男女変更や途中参加にも同じ経過位置を反映する。
- 復帰モーション中はスタン表示を解除する。空中被弾時の着地待ちと持続時間は既存のPlayerControllerが管理し、表示側はそのスタンフラグに追従する。
- `PlayerStunSpriteEffect` は `Player.prefab` の背後に配置し、`PlayerAnimationController` の同期済みスタン開始時刻から連番の再生位置を求める。`PlayerNetworkProfile` の所属チームから相手チームの連番を選び、未設定時は共通の連番を使う。試合中の各カメラにスプライトを正対させ、素材はPrefabのInspectorで指定する。

### 受け身から着地復帰への接続

- PlayerAnimationControllerの着地部分クラスは、姿勢評価後に左右の手首から着地面方向へ接地を検出し、両方の接地が揃った時点、またはPassiveの再生終了時にLandingへ切り替える。判定はOwnerが行い、既存の特殊移動段階・開始時刻の同期を共用する。
- 接地距離・地面レイヤー・復帰時間はSpecialMoveLandingSettingsで共用し、男女の手首参照はPlayerPrefabに保持する。PassiveとLandingの間も地上移動・加減速・接地検知を継続し、投球や新規の特殊移動を制限する。受け身の開始・終了では速度をリセットせず、スタン・リスポーン・試合制限は別に評価する。

- 受け身の移動慣性: PlayerController.HandleLandedからISurfaceMover.BeginLandingMomentumを呼び、PlayerSurfaceMover.Landingが着地方向の初速と追加慣性の減衰を管理する。設定はSpecialMoveLandingSettingsで共有し、通常の歩行加減速と追加分を分離する。逆入力で減衰を早め、未接地・スタン・離陸・リスポーン・試合制限で持ち越しを防ぐ。

## プレイヤーアニメーションの共通制御 (2026-12-07)

この節は、従来の動作別の再生・遷移方式についての記述を更新する現行設計です。

- PlayerAnimationControllerはゲーム側からの要求を受け、通常移動・特殊移動・投球・取得・リスポーン・スタンを同じPlayerAnimationState形式 (動作ID・開始時刻・版番号) でOwnerから同期する。動作別partialは既存の呼び出し口とゲーム処理との接続を担当する。
- PlayerAnimationCatalogが全動作のクリップ・ループ・ブレンド時間・再生終了後の遷移・通知フレームを保持する。終了判定・連続再生・通知の重複防止は共通処理に集約する。JumpからFallへの切り替えなど、ゲームの進行で決まる遷移はゲーム側の通知で要求する。
- PlayerAnimationPlaybackが全モデル・全レイヤーの再生位置とブレンドを適用する。男女の表示切り替え時にも開始時刻から位置を復元し、プレイヤーと触手で素材の長さが違っても同じ段階・正規化位置を共有する。用途別のレイヤーは保持し、Animatorの自動遷移は使用しない。
- PlayerAnimationCatalogSynchronizerがEditorでカタログのクリップ参照をAnimatorステートへ反映する。クリップを変更する入口はカタログとし、再生時間の参照と実際のMotionの食い違いを防ぐ。
- PlayerLandingContactDetectorは両手首の接地だけを検出する。アニメーション側はその結果を受けてLandingへの遷移を要求し、Passiveの再生終了による移行は共通カタログの定義で行う。
- BallAcquisitionAnimationSettingsには取得距離・置きボールの速度判定値とカタログ参照を保持する。サーバーの引き寄せ処理が使う再生時間も同じカタログから得る。SpecialMoveLandingSettingsには接地判定・移動慣性の値を保持し、クリップ参照は持たない。旧ThrowAnimationSettingsは共通カタログへ移行した。

- 奪取スタン: ElectricAction.TryStealAndStunがTryStealHolderの成功 (元所持者からの切り離し完了) 直後に時刻付きOwner RPCを送る。PlayerController.Stunが通信中の経過時間と空中での消費時間を差し引き、着地後は残り時間だけ操作を制限する。空中で期限が切れた場合は通常の着地へ戻る。通常投球・パス・未所持ボールの引き寄せはスタン要求を送らない。

### 特殊移動のボール所持差し替え (2026-12-12)
- 共通アニメーション定義は通常版と任意の所持版の体・触手参照を保持する。`GetBinding` が所持状態から参照を選び、未設定なら通常版を使う。
- `PlayerAnimationController` は既存の所持状態を共通再生処理へ渡す。`PlayerAnimationPlayback` は参照先ステートの変更も検知し、段階ID・開始時刻・版番号を変えず同じ再生位置へ切り替える。遷移・完了判定と長さの異なる触手の同期は通常版の共通時間軸に従う。
- Editorのカタログ同期は所持版ステートのクリップ参照も反映する。触手のメッシュ差し替えは既存の設定・管理処理を利用する。

### 所持ボールによる受け身の接地判定 (2026-12-12)
- ボールの所持反映時に、所持者へ対象ボールの参照も渡す。解放・リセット時は参照を解除する。
- 接地検出は未所持なら両手首、所持中なら表示中の所持ジョイントへ配置した球の表面を使う。球の中心オフセット・実半径は物理Colliderから取得し、描画と同様にジョイントのScaleでは拡大しない。所持中は無効になるColliderのboundsや物理本体の更新順序に依存しない。
- 球の接地は地面法線方向へのSphereCastで検出し、既存の接地距離・地面レイヤー設定を共用する。所持変更で接地履歴を初期化する。接地後の再生要求と再生終了によるPassive→Landingは既存の共通遷移に従う。

## 特殊移動待機の方向ブレンド

- PlayerSurfaceMoverは地上の特殊移動構え開始・待機中だけ、Inspectorの構え移動速度で通常の地上移動速度を上書きする。設定が0なら通常速度を使い、ボール所持時の速度倍率は選択後に適用する。
- プレイヤーのアニメーション層は地上の特殊移動待機に限って移動入力の2軸を別途同期する。所持・非所持とも方向の変更で待機の再生位相を継続する。
- 共通カタログは所持・非所持ごとに身体と触手の方向設定を参照する。各Blend Treeは中央の待機と前後左右を持ち、斜め入力では隣接する2方向を混ぜる。
- Editor側のカタログ同期は、通常待機ステートのMotionを中央と4方向のBlend Treeへ同期する。重要な入口は `PlayerAnimationCatalogSynchronizer.Synchronize`。素材・設定の変更時にもBlend Treeを単一クリップへ戻さない。
- `Tools > Animation > Build Player Backward Aim Clip` は後退素材から背骨と触手・デバイスの取り付け位置に共通する前後移動を除いた派生クリップを生成し、身体の方向ブレンドへ登録する。
- `Tools > Animation > Verify Player Aim Blend` は身体2モデルの参照、単方向・斜め・浅い入力、後ろ・斜め後ろのループ境界、位相継続と所持用待機への切り替えを検証する。複数クライアント間の通信表示と操作時の見た目は、別途Play Modeで確認する。

## 空中での特殊移動再発動

- アニメーション層は飛行中に空中用の構え開始・待機・再発動を選ぶ。同じ動作IDに所持・非所持それぞれの身体と触手の素材を登録し、所持状態に応じて差し替える。
- 空中追加移動では解放時の着地点をPlayerControllerに予約し、Air JumpのFBX上の100F(クリップ開始から20F)の通知で移動方向を切り替え、回数とリソースを消費する。Air Jumpは180Fまで再生してFallへ遷移する。着地・スタン・復帰で予約を解除する。
- 身体と触手は共通カタログの各クリップを使用し、触手は既存のステート別メッシュ切り替えで表示する。地上待機の方向ブレンドは空中用待機へ適用しない。所持時の専用参照を優先する。
- Editorの登録入口は `Tools > Animation > Setup Player Air Animations`、検証入口は `Tools > Animation > Verify Player Air Animations`。所持・非所持それぞれの構え開始・待機・再発動を扱う。

## 触手の通常待機における方向ブレンド

- 身体と触手は各自の方向設定を参照し、アニメーション層で補間・同期した同じ2軸入力と共通の再生位相を使う。
- Editorの変換層は元FBXを維持し、位置・UV・面の向きと接続・重複頂点の変形を検証して中央と4方向の頂点を対応付ける。対応を確定できない素材は生成を中止する。
- 所持・非所持それぞれの派生メッシュと5本の派生クリップは `Assets/Animation/Generated/` に置く。変形データはバイナリの専用コンテナ内に保持し、クリップは各方向の全変形チャンネルを明示して残留を防ぐ。
- `Tools > Animation > Build Tentacle Aim Blend` が生成・接続・検証の入口となる。元素材から得た姿勢と実際のAnimator出力を身体側と共有する入力・位相で比較し、9方向のプレビューを `Logs/TentacleAimBlendPreview.png` に出力する。
- 触手の描画層はメッシュ切り替えに伴うAnimator再設定時に数値・真偽パラメーターを保存・復元する。これにより方向ブレンドが一時的に中央へ戻ることを防ぐ。

## チュートリアルNPC・スコープ隔離 (GameScene複数人同時運用)

- `Tutorial/TutorialScope` がチュートリアル用NPCおよびチュートリアル用ボールに担当プレイヤーの `ClientId` を紐づけ、`NetworkObject.CheckObjectVisibility` で担当クライアント以外へのネットワーク可視性を遮断します。Host端末上でも `IsVisibleToLocalPlayer` / `CanInteract` により他エリアのNPC・ボールをロックオン・UI・シルエット・音響・衝突判定から除外します。
- `BallController`・`PlayerBallCarrier`・`ElectricAction`・`LockOnManager`・`PlayerWorldTargetUI` の個体識別を `NetworkObjectId` ベースへ拡張し、Hostプレイヤー(`ClientId == 0`)とサーバー所有NPC(`OwnerClientId == 0`)のID衝突を防ぎます。
- `Player/Interfaces/IStunnable` を `PlayerController` と `TutorialNpcController` の双方で実装し、`ElectricAction` および `PlayerAnimationController` から共通のスタン判定・適用経路を利用します。
- `Tutorial/TutorialNpcController` が外部(チュートリアル管理・UI)からの初期化・奪取命令・返球命令・リセット・破棄窓口を提供し、実処理は `Tutorial/TutorialNpcBallAction` がインゲームと同一のアニメーション/引き寄せ/追尾パス経路で実行します。
