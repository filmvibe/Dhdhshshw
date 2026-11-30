using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class TutorialManager : MonoBehaviour, IWorldSerializationParticipant
	{
		private const string WorldSerializationSectionId = "tutorial.progress";

		[Header("UI")]
		[SerializeField]
		private GameObject messageContainer;

		[SerializeField]
		private TMP_Text message;

		[SerializeField]
		private TMP_Text miniTitle;

		[SerializeField]
		private Image sprite;

		[SerializeField]
		private TMP_Text key_held_text;

		[SerializeField]
		private TMP_Text key_text;

		[Header("Tutorial Data")]
		[SerializeField]
		private TutorialData tutorialData;

		private readonly HashSet<TutorialEnum> completedTutorials = new HashSet<TutorialEnum>();

		private readonly HashSet<TutorialEnum> requestedTutorials = new HashSet<TutorialEnum>();

		private TutorialEnum? activeTutorial;

		private Coroutine subscriptionRoutine;

		private PlayerController subscribedPlayerController;

		private HandService subscribedHandService;

		private CommandService subscribedCommandService;

		private Autonomy subscribedAutonomyManager;

		private BuildPartUI subscribedBuildPartUI;

		private BuildPlanManager subscribedBuildPlanManager;

		private readonly List<AxeTool> subscribedAxeTools = new List<AxeTool>();

		private BlueprintTool subscribedBlueprintTool;

		private bool wasHandCarrying;

		private bool hasMarkedBuildPlan;

		private int markedBuildPlanCount;

		private bool firstBuildPlanPlaced;

		private bool treeChopped;

		private bool manualConstructionCompleted;

		private bool secondBuildPlanReady;

		private bool promptHandled;

		private bool tutorialAccepted;

		private bool tutorialStarted;

		private TutorialEnum? lastAudioTutorial;

		private static readonly TutorialEnum[] GeneralTutorialOrder = new TutorialEnum[9]
		{
			TutorialEnum.PAUSE,
			TutorialEnum.FOLLOW,
			TutorialEnum.UNFOLLOW,
			TutorialEnum.GRAB,
			TutorialEnum.HOLSTER_RIGHT,
			TutorialEnum.UNHOLSTER_RIGHT,
			TutorialEnum.THROW,
			TutorialEnum.COMMAND_GO_TO,
			TutorialEnum.SCROLL_TOOL
		};

		private static readonly TutorialEnum[] AxeTutorialOrder = new TutorialEnum[3]
		{
			TutorialEnum.AXE_PICKUP,
			TutorialEnum.AUTO_BUILD,
			TutorialEnum.AXE_DROPOFF
		};

		private static readonly TutorialEnum[] BlueprintTutorialOrder = new TutorialEnum[4]
		{
			TutorialEnum.BLUEPRINT_MENU,
			TutorialEnum.BLUEPRINT_ROTATE,
			TutorialEnum.BLUEPRINT_MARK,
			TutorialEnum.BLUEPRINT_DELETE
		};

		private static readonly TutorialEnum[] MalletTutorialOrder = new TutorialEnum[3]
		{
			TutorialEnum.MALLET_PICKUP,
			TutorialEnum.MALLET_SCROLL,
			TutorialEnum.MALLET_CONSTRUCT
		};

		private static readonly TutorialEnum[] LateTutorialOrder = new TutorialEnum[1] { TutorialEnum.ATTACK };

		public bool PromptHandled => promptHandled;

		public bool TutorialAccepted => tutorialAccepted;

		public bool TutorialStarted => tutorialStarted;

		public TutorialEnum? ActiveTutorial => activeTutorial;

		private bool IsPreparationComplete
		{
			get
			{
				if (treeChopped)
				{
					return firstBuildPlanPlaced;
				}
				return false;
			}
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("tutorial.progress", this, 1000, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		private void Awake()
		{
			EnsureSerializedData();
			SetVisible(visible: false);
		}

		private void OnValidate()
		{
			EnsureSerializedData();
		}

		private void Start()
		{
			EnsureSerializedData();
			StartCoroutine(InitializeTutorial());
		}

		private void OnEnable()
		{
			BoolLimitGroup<PlayerController.ReasonToShowCursor> showCursor = PlayerController.showCursor;
			showCursor.onUpdate = (Action)Delegate.Combine(showCursor.onUpdate, new Action(OnCursorVisibilityChanged));
			if (subscriptionRoutine == null)
			{
				subscriptionRoutine = StartCoroutine(SubscribeOnNextFrame());
			}
		}

		private void OnDisable()
		{
			if (subscriptionRoutine != null)
			{
				StopCoroutine(subscriptionRoutine);
				subscriptionRoutine = null;
			}
			BoolLimitGroup<PlayerController.ReasonToShowCursor> showCursor = PlayerController.showCursor;
			showCursor.onUpdate = (Action)Delegate.Remove(showCursor.onUpdate, new Action(OnCursorVisibilityChanged));
			subscribedPlayerController?.SetAllowCyclingTools(allow: true);
			UnsubscribeGameplayEvents();
			SetVisible(visible: false);
		}

		private IEnumerator SubscribeOnNextFrame()
		{
			yield return null;
			subscriptionRoutine = null;
			SubscribeGameplayEvents();
		}

		private void SubscribeGameplayEvents()
		{
			UnsubscribeGameplayEvents();
			subscribedPlayerController = World.playerController;
			if (subscribedPlayerController != null)
			{
				subscribedPlayerController.SetAllowCyclingTools(allow: true);
				subscribedPlayerController.onToolSelected += OnToolSelected;
				subscribedPlayerController.onToolScrolled += OnToolScrolled;
				subscribedPlayerController.onPauseMenuOpened += OnPauseMenuOpened;
				IReadOnlyList<Tool> tools = subscribedPlayerController.Tools;
				if (tools != null)
				{
					for (int i = 0; i < tools.Count; i++)
					{
						if (tools[i] is AxeTool axeTool)
						{
							axeTool.onTreeChopped += OnTreeChopped;
							subscribedAxeTools.Add(axeTool);
						}
						else if (tools[i] is BlueprintTool blueprintTool)
						{
							subscribedBlueprintTool = blueprintTool;
							blueprintTool.onRotated += OnBlueprintRotated;
						}
					}
				}
			}
			subscribedHandService = PlayerController.hand;
			if (subscribedHandService != null)
			{
				subscribedHandService.onHandCarryChanged += OnHandCarryChanged;
				subscribedHandService.onHolsterChanged += OnHolsterChanged;
				subscribedHandService.onThrowCompleted += OnThrowCompleted;
				wasHandCarrying = subscribedHandService.IsHandCarrying;
			}
			subscribedCommandService = World.commandService;
			if (subscribedCommandService != null)
			{
				subscribedAutonomyManager = subscribedCommandService.AutonomyManager;
				subscribedCommandService.onQuickFollowStarted += OnQuickFollowStarted;
				subscribedCommandService.onFollowStopped += OnFollowStopped;
				subscribedCommandService.onGoToCommand += OnGoToCommand;
				subscribedCommandService.onPickupCommand += OnPickupCommand;
				subscribedCommandService.onDropoffCommand += OnDropoffCommand;
				subscribedCommandService.onDropoffCompleted += OnDropoffCompleted;
				subscribedCommandService.onAttackCommand += OnAttackCommand;
				subscribedCommandService.onAutoBuildCommand += OnAutoBuildCommand;
			}
			subscribedBuildPartUI = World.buildPartUI ?? UnityEngine.Object.FindAnyObjectByType<BuildPartUI>(FindObjectsInactive.Include);
			if (subscribedBuildPartUI != null)
			{
				subscribedBuildPartUI.onBuildMenuOpened += OnBuildMenuOpened;
				subscribedBuildPartUI.onBuildPartSelected += OnBuildPartSelected;
			}
			subscribedBuildPlanManager = World.buildPlanManager;
			if (subscribedBuildPlanManager != null)
			{
				subscribedBuildPlanManager.onBuildPlanCreated += OnBuildPlanCreated;
				subscribedBuildPlanManager.onBuildPlanRemoved += OnBuildPlanRemoved;
				subscribedBuildPlanManager.onBuildPlanConstructed += OnBuildPlanConstructed;
			}
		}

		private void UnsubscribeGameplayEvents()
		{
			if (subscribedPlayerController != null)
			{
				subscribedPlayerController.onToolSelected -= OnToolSelected;
				subscribedPlayerController.onToolScrolled -= OnToolScrolled;
				subscribedPlayerController.onPauseMenuOpened -= OnPauseMenuOpened;
			}
			for (int i = 0; i < subscribedAxeTools.Count; i++)
			{
				if (subscribedAxeTools[i] != null)
				{
					subscribedAxeTools[i].onTreeChopped -= OnTreeChopped;
				}
			}
			subscribedAxeTools.Clear();
			if (subscribedBlueprintTool != null)
			{
				subscribedBlueprintTool.onRotated -= OnBlueprintRotated;
			}
			subscribedBlueprintTool = null;
			if (subscribedHandService != null)
			{
				subscribedHandService.onHandCarryChanged -= OnHandCarryChanged;
				subscribedHandService.onHolsterChanged -= OnHolsterChanged;
				subscribedHandService.onThrowCompleted -= OnThrowCompleted;
			}
			if (subscribedCommandService != null)
			{
				subscribedCommandService.onQuickFollowStarted -= OnQuickFollowStarted;
				subscribedCommandService.onFollowStopped -= OnFollowStopped;
				subscribedCommandService.onGoToCommand -= OnGoToCommand;
				subscribedCommandService.onPickupCommand -= OnPickupCommand;
				subscribedCommandService.onDropoffCommand -= OnDropoffCommand;
				subscribedCommandService.onDropoffCompleted -= OnDropoffCompleted;
				subscribedCommandService.onAttackCommand -= OnAttackCommand;
				subscribedCommandService.onAutoBuildCommand -= OnAutoBuildCommand;
			}
			if (subscribedBuildPartUI != null)
			{
				subscribedBuildPartUI.onBuildMenuOpened -= OnBuildMenuOpened;
				subscribedBuildPartUI.onBuildPartSelected -= OnBuildPartSelected;
			}
			if (subscribedBuildPlanManager != null)
			{
				subscribedBuildPlanManager.onBuildPlanCreated -= OnBuildPlanCreated;
				subscribedBuildPlanManager.onBuildPlanRemoved -= OnBuildPlanRemoved;
				subscribedBuildPlanManager.onBuildPlanConstructed -= OnBuildPlanConstructed;
			}
			subscribedPlayerController = null;
			subscribedHandService = null;
			subscribedCommandService = null;
			subscribedAutonomyManager = null;
			subscribedBuildPartUI = null;
			subscribedBuildPlanManager = null;
		}

		private void OnQuickFollowStarted()
		{
			CompleteTutorial(TutorialEnum.FOLLOW);
		}

		private void OnPauseMenuOpened()
		{
			CompleteTutorial(TutorialEnum.PAUSE);
		}

		private void OnFollowStopped()
		{
			CompleteTutorial(TutorialEnum.UNFOLLOW);
		}

		private void OnGoToCommand()
		{
			CompleteTutorial(TutorialEnum.COMMAND_GO_TO);
		}

		private void OnToolScrolled(Tool oldTool, Tool newTool)
		{
			CompleteTutorial(TutorialEnum.SCROLL_TOOL);
			if (newTool != null && newTool.toolEnum == Tool.ToolEnum.BLUEPRINT)
			{
				ActivateTutorial(TutorialEnum.BLUEPRINT_MENU);
			}
			if (newTool != null && newTool.toolEnum == Tool.ToolEnum.MALLET)
			{
				RequestMalletConstructionTutorials();
				CompleteRequestedTutorial(TutorialEnum.MALLET_SCROLL);
				if (IsCompleted(TutorialEnum.MALLET_SCROLL))
				{
					ActivateTutorial(TutorialEnum.MALLET_CONSTRUCT);
				}
			}
		}

		private void OnToolSelected(Tool oldTool, Tool newTool)
		{
			if (newTool != null && newTool.toolEnum == Tool.ToolEnum.BLUEPRINT)
			{
				ActivateTutorial(TutorialEnum.BLUEPRINT_MENU);
			}
			if (newTool != null && newTool.toolEnum == Tool.ToolEnum.MALLET)
			{
				RequestMalletConstructionTutorials();
				CompleteRequestedTutorial(TutorialEnum.MALLET_SCROLL);
				if (IsCompleted(TutorialEnum.MALLET_SCROLL))
				{
					ActivateTutorial(TutorialEnum.MALLET_CONSTRUCT);
				}
			}
			RefreshTutorialVisibility();
		}

		private void OnHandCarryChanged()
		{
			bool flag = subscribedHandService != null && subscribedHandService.IsHandCarrying;
			if (flag && !wasHandCarrying)
			{
				CompleteTutorial(TutorialEnum.GRAB);
				if (HasCarriedPlank() && IsPreparationComplete && !manualConstructionCompleted)
				{
					RequestMalletConstructionTutorials();
				}
				else if (IsCompleted(TutorialEnum.THROW) && !IsCompleted(TutorialEnum.HOLSTER_RIGHT))
				{
					ActivateTutorial(TutorialEnum.HOLSTER_RIGHT);
				}
			}
			wasHandCarrying = flag;
		}

		private void OnHolsterChanged(bool holstered)
		{
			CompleteTutorial(holstered ? TutorialEnum.HOLSTER_RIGHT : TutorialEnum.UNHOLSTER_RIGHT);
		}

		private void OnThrowCompleted(bool actuallyThrown)
		{
			if (actuallyThrown)
			{
				CompleteTutorial(TutorialEnum.THROW);
			}
		}

		private void OnTreeChopped()
		{
			treeChopped = true;
			if (firstBuildPlanPlaced)
			{
				ActivateTutorial(TutorialEnum.AXE_PICKUP);
			}
			RefreshTutorialVisibility();
		}

		private void OnPickupCommand(RigidTransform rigid)
		{
			if (!(rigid == null) && rigid.SelfMaterial == ConstructionMaterial.PLANK && IsCurrentTool(Tool.ToolEnum.AXE))
			{
				CompleteRequestedTutorial(TutorialEnum.AXE_PICKUP);
				if (secondBuildPlanReady)
				{
					ActivateTutorial(TutorialEnum.AUTO_BUILD);
				}
				else
				{
					RequestMalletConstructionTutorials();
				}
			}
		}

		private void OnDropoffCommand()
		{
			if (IsPreparationComplete && IsCompleted(TutorialEnum.AXE_PICKUP) && IsCurrentTool(Tool.ToolEnum.AXE))
			{
				ActivateTutorial(TutorialEnum.AXE_DROPOFF);
			}
		}

		private void OnDropoffCompleted()
		{
			CompleteTutorial(TutorialEnum.AXE_DROPOFF);
		}

		private void OnBuildMenuOpened()
		{
			CompleteTutorial(TutorialEnum.BLUEPRINT_MENU);
		}

		private void OnBuildPartSelected(BuildPart buildPart)
		{
			if (buildPart != null && IsCompleted(TutorialEnum.BLUEPRINT_MENU))
			{
				ActivateTutorial(TutorialEnum.BLUEPRINT_ROTATE);
			}
		}

		private void OnBlueprintRotated()
		{
			if (activeTutorial == TutorialEnum.BLUEPRINT_ROTATE)
			{
				CompleteTutorial(TutorialEnum.BLUEPRINT_ROTATE);
				ActivateTutorial(TutorialEnum.BLUEPRINT_MARK);
			}
		}

		private void OnBuildPlanCreated(BuildPlanManager.BuildPlan buildPlan)
		{
			markedBuildPlanCount++;
			hasMarkedBuildPlan = true;
			secondBuildPlanReady = true;
			CompleteRequestedTutorial(TutorialEnum.BLUEPRINT_MARK);
			if (!firstBuildPlanPlaced)
			{
				firstBuildPlanPlaced = true;
				if (treeChopped)
				{
					ActivateTutorial(TutorialEnum.AXE_PICKUP);
				}
			}
			else if (manualConstructionCompleted)
			{
				ActivateTutorial(TutorialEnum.AUTO_BUILD);
			}
			else
			{
				RequestMalletConstructionTutorials();
			}
		}

		private void OnBuildPlanRemoved(BuildPlanManager.BuildPlan buildPlan)
		{
			markedBuildPlanCount = Mathf.Max(0, markedBuildPlanCount - 1);
			hasMarkedBuildPlan = markedBuildPlanCount > 0;
			secondBuildPlanReady = markedBuildPlanCount > 0;
			if (IsCurrentTool(Tool.ToolEnum.BLUEPRINT) && !manualConstructionCompleted)
			{
				CompleteTutorial(TutorialEnum.BLUEPRINT_DELETE);
			}
			RefreshTutorialVisibility();
		}

		private void OnBuildPlanConstructed(BuildPlanManager.BuildPlan buildPlan)
		{
			if (IsCurrentTool(Tool.ToolEnum.MALLET) && requestedTutorials.Contains(TutorialEnum.MALLET_CONSTRUCT))
			{
				manualConstructionCompleted = true;
				secondBuildPlanReady = markedBuildPlanCount > 0;
				CompleteRequestedTutorial(TutorialEnum.MALLET_CONSTRUCT);
			}
		}

		private void OnAutoBuildCommand()
		{
			if (secondBuildPlanReady && activeTutorial == TutorialEnum.AUTO_BUILD)
			{
				CompleteTutorial(TutorialEnum.AUTO_BUILD);
			}
		}

		private void OnAttackCommand()
		{
			if (AreAllNonAttackTutorialsComplete() && activeTutorial == TutorialEnum.ATTACK && requestedTutorials.Contains(TutorialEnum.ATTACK))
			{
				CompleteRequestedTutorial(TutorialEnum.ATTACK);
			}
		}

		private bool IsCurrentTool(Tool.ToolEnum toolEnum)
		{
			if (subscribedPlayerController != null && subscribedPlayerController.CurrentTool != null)
			{
				return subscribedPlayerController.CurrentTool.toolEnum == toolEnum;
			}
			return false;
		}

		private bool HasCarriedPlank()
		{
			if (subscribedHandService == null)
			{
				return false;
			}
			List<RigidTransform> list = subscribedHandService.CollectAllCarriedRigids();
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i] != null && list[i].SelfMaterial == ConstructionMaterial.PLANK)
				{
					return true;
				}
			}
			return false;
		}

		private bool AreAllNonAttackTutorialsComplete()
		{
			Array values = Enum.GetValues(typeof(TutorialEnum));
			for (int i = 0; i < values.Length; i++)
			{
				TutorialEnum tutorialEnum = (TutorialEnum)values.GetValue(i);
				if (tutorialEnum != TutorialEnum.ATTACK)
				{
					TutorialData.TutorialStep tutorialStep = ((tutorialData != null) ? tutorialData.GetStep(tutorialEnum) : null);
					if ((tutorialStep == null || !tutorialStep.optional) && !completedTutorials.Contains(tutorialEnum))
					{
						return false;
					}
				}
			}
			return true;
		}

		private void RequestMalletConstructionTutorials()
		{
			if (!IsPreparationComplete || !hasMarkedBuildPlan || manualConstructionCompleted)
			{
				return;
			}
			if (!HasCarriedPlank())
			{
				ActivateTutorial(TutorialEnum.MALLET_PICKUP);
				return;
			}
			ActivateTutorial(TutorialEnum.MALLET_PICKUP);
			if (IsCurrentTool(Tool.ToolEnum.MALLET))
			{
				CompleteRequestedTutorial(TutorialEnum.MALLET_PICKUP);
				if (IsCompleted(TutorialEnum.MALLET_PICKUP))
				{
					ActivateTutorial(TutorialEnum.MALLET_CONSTRUCT);
				}
			}
		}

		private IEnumerator InitializeTutorial()
		{
			yield return null;
			if (promptHandled)
			{
				if (tutorialAccepted && tutorialStarted)
				{
					ResumeTutorial();
				}
			}
			else if (World.promptUI == null)
			{
				Debug.LogWarning("[TutorialManager] Tutorial prompt could not be shown because PromptUI is missing.", this);
			}
			else
			{
				World.promptUI.Prompt(alert: false, "Play Tutorial?", HandleTutorialPrompt);
			}
		}

		private void HandleTutorialPrompt(bool accepted)
		{
			promptHandled = true;
			tutorialAccepted = accepted;
			if (accepted)
			{
				tutorialStarted = true;
				ResumeTutorial();
			}
		}

		public void StartTutorial(TutorialEnum tutorialId)
		{
			EnsureSerializedData();
			promptHandled = true;
			tutorialAccepted = true;
			tutorialStarted = true;
			ActivateTutorial(tutorialId);
		}

		public TutorialStatus GetStatus(TutorialEnum tutorialId)
		{
			if (completedTutorials.Contains(tutorialId))
			{
				return TutorialStatus.COMPLETED;
			}
			if (activeTutorial == tutorialId)
			{
				return TutorialStatus.ACTIVE;
			}
			return TutorialStatus.NOT_STARTED;
		}

		public bool IsCompleted(TutorialEnum tutorialId)
		{
			return completedTutorials.Contains(tutorialId);
		}

		public void CompleteTutorial(TutorialEnum tutorialId)
		{
			if (tutorialStarted && tutorialAccepted && !completedTutorials.Contains(tutorialId) && activeTutorial == tutorialId)
			{
				requestedTutorials.Remove(tutorialId);
				completedTutorials.Add(tutorialId);
				if (activeTutorial == tutorialId)
				{
					activeTutorial = null;
				}
				RefreshTutorialVisibility();
			}
		}

		private void CompleteRequestedTutorial(TutorialEnum tutorialId)
		{
			if (tutorialStarted && tutorialAccepted && !completedTutorials.Contains(tutorialId) && requestedTutorials.Contains(tutorialId))
			{
				requestedTutorials.Remove(tutorialId);
				completedTutorials.Add(tutorialId);
				if (activeTutorial == tutorialId)
				{
					activeTutorial = null;
				}
				RefreshTutorialVisibility();
			}
		}

		public void ActivateTutorial(TutorialEnum tutorialId)
		{
			if (!completedTutorials.Contains(tutorialId))
			{
				requestedTutorials.Add(tutorialId);
				RefreshTutorialVisibility();
			}
		}

		private void ResumeTutorial()
		{
			RefreshTutorialVisibility();
		}

		private void RefreshTutorialVisibility()
		{
			subscribedPlayerController?.SetAllowCyclingTools(allow: true);
			if (!tutorialStarted || !tutorialAccepted || PlayerController.showCursor.value)
			{
				SetVisible(visible: false);
				return;
			}
			if (activeTutorial.HasValue && IsToolTutorial(activeTutorial.Value) && !CanShowTutorial(activeTutorial.Value))
			{
				activeTutorial = null;
			}
			TutorialEnum? nextGeneralTutorial = GetNextGeneralTutorial();
			if (!IsCompleted(TutorialEnum.SCROLL_TOOL) && nextGeneralTutorial.HasValue)
			{
				SetActiveTutorial(nextGeneralTutorial.Value);
				return;
			}
			TutorialEnum? currentToolTutorial = GetCurrentToolTutorial();
			if (currentToolTutorial.HasValue)
			{
				SetActiveTutorial(currentToolTutorial.Value);
				return;
			}
			nextGeneralTutorial = GetNextGeneralTutorial();
			if (nextGeneralTutorial.HasValue)
			{
				SetActiveTutorial(nextGeneralTutorial.Value);
				return;
			}
			activeTutorial = null;
			SetVisible(visible: false);
		}

		private void SetActiveTutorial(TutorialEnum tutorialId)
		{
			activeTutorial = tutorialId;
			ShowTutorial(tutorialId);
		}

		private TutorialEnum? GetCurrentToolTutorial()
		{
			if (subscribedPlayerController == null || subscribedPlayerController.CurrentTool == null)
			{
				return null;
			}
			TutorialEnum[] toolTutorialOrder = GetToolTutorialOrder(subscribedPlayerController.CurrentTool.toolEnum);
			foreach (TutorialEnum tutorialEnum in toolTutorialOrder)
			{
				if (!completedTutorials.Contains(tutorialEnum) && requestedTutorials.Contains(tutorialEnum))
				{
					return tutorialEnum;
				}
			}
			return null;
		}

		private TutorialEnum? GetNextGeneralTutorial()
		{
			for (int i = 0; i < GeneralTutorialOrder.Length; i++)
			{
				TutorialEnum tutorialEnum = GeneralTutorialOrder[i];
				if (!completedTutorials.Contains(tutorialEnum))
				{
					return tutorialEnum;
				}
			}
			if (!AreAllNonAttackTutorialsComplete())
			{
				return null;
			}
			for (int j = 0; j < LateTutorialOrder.Length; j++)
			{
				TutorialEnum tutorialEnum2 = LateTutorialOrder[j];
				if (!completedTutorials.Contains(tutorialEnum2))
				{
					requestedTutorials.Add(tutorialEnum2);
					return tutorialEnum2;
				}
			}
			return null;
		}

		private static TutorialEnum[] GetToolTutorialOrder(Tool.ToolEnum toolEnum)
		{
			return toolEnum switch
			{
				Tool.ToolEnum.AXE => AxeTutorialOrder, 
				Tool.ToolEnum.BLUEPRINT => BlueprintTutorialOrder, 
				Tool.ToolEnum.MALLET => MalletTutorialOrder, 
				_ => Array.Empty<TutorialEnum>(), 
			};
		}

		private static bool IsToolTutorial(TutorialEnum tutorialId)
		{
			if ((uint)(tutorialId - 8) <= 8u || tutorialId == TutorialEnum.BLUEPRINT_ROTATE)
			{
				return true;
			}
			return false;
		}

		private bool CanShowTutorial(TutorialEnum tutorialId)
		{
			if (PlayerController.showCursor.value)
			{
				return false;
			}
			if (!IsToolTutorial(tutorialId))
			{
				return true;
			}
			switch (tutorialId)
			{
			case TutorialEnum.AXE_PICKUP:
			case TutorialEnum.AXE_DROPOFF:
			case TutorialEnum.AUTO_BUILD:
				return IsCurrentTool(Tool.ToolEnum.AXE);
			case TutorialEnum.BLUEPRINT_MENU:
			case TutorialEnum.BLUEPRINT_MARK:
			case TutorialEnum.BLUEPRINT_DELETE:
			case TutorialEnum.BLUEPRINT_ROTATE:
				return IsCurrentTool(Tool.ToolEnum.BLUEPRINT);
			case TutorialEnum.MALLET_PICKUP:
			case TutorialEnum.MALLET_SCROLL:
			case TutorialEnum.MALLET_CONSTRUCT:
				return IsCurrentTool(Tool.ToolEnum.MALLET);
			default:
				return false;
			}
		}

		private void OnCursorVisibilityChanged()
		{
			RefreshTutorialVisibility();
		}

		private void SetVisible(bool visible)
		{
			if (messageContainer != null)
			{
				messageContainer.SetActive(visible);
			}
		}

		private void EnsureSerializedData()
		{
			tutorialData?.EnsureSerializedData();
		}

		private void ShowTutorial(TutorialEnum tutorialId)
		{
			EnsureSerializedData();
			if (tutorialData == null)
			{
				return;
			}
			if (!CanShowTutorial(tutorialId))
			{
				SetVisible(visible: false);
				return;
			}
			TutorialData.TutorialStep step = tutorialData.GetStep(tutorialId);
			if (step != null)
			{
				if (message != null)
				{
					message.text = step.message;
				}
				if (miniTitle != null)
				{
					miniTitle.text = step.miniTitle;
				}
				InputSprite? spriteType = null;
				if (step.sprite != InputSprite.NONE)
				{
					spriteType = step.sprite;
				}
				SetSprite(spriteType);
				SetKeyText(step, spriteType);
				SetVisible(visible: true);
				if (tutorialData.tutorialDisplayed != null && lastAudioTutorial != tutorialId)
				{
					World.soundManager?.PlayOneShot(tutorialData.tutorialDisplayed);
					lastAudioTutorial = tutorialId;
				}
			}
		}

		private void SetSprite(InputSprite? spriteType)
		{
			Sprite sprite = null;
			if (spriteType.HasValue && tutorialData != null && tutorialData.inputSprites != null)
			{
				int value = (int)spriteType.Value;
				if (value >= 0 && value < tutorialData.inputSprites.Length)
				{
					sprite = tutorialData.inputSprites[value];
				}
			}
			if (this.sprite != null)
			{
				this.sprite.sprite = sprite;
				this.sprite.enabled = sprite != null;
				LayoutElement component = this.sprite.GetComponent<LayoutElement>();
				if (component != null)
				{
					component.minWidth = ((sprite != null) ? sprite.rect.width : 0f);
					component.minHeight = ((sprite != null) ? sprite.rect.height : 0f);
					component.preferredWidth = ((sprite != null) ? sprite.rect.width : 0f);
					component.preferredHeight = ((sprite != null) ? sprite.rect.height : 0f);
				}
			}
		}

		private void SetKeyText(TutorialData.TutorialStep step, InputSprite? spriteType)
		{
			bool flag = spriteType == InputSprite.KEY_HOLD;
			bool flag2 = spriteType == InputSprite.KEY;
			if (key_held_text != null)
			{
				key_held_text.text = (flag ? step.key : string.Empty);
				key_held_text.gameObject.SetActive(flag);
			}
			if (key_text != null)
			{
				key_text.text = (flag2 ? step.key : string.Empty);
				key_text.gameObject.SetActive(flag2);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.WriteSerializationMagic(binaryWriter, 84, 85, 84);
				binaryWriter.Write(promptHandled);
				binaryWriter.Write(tutorialAccepted);
				binaryWriter.Write(tutorialStarted);
				binaryWriter.Write(markedBuildPlanCount);
				binaryWriter.Write(firstBuildPlanPlaced);
				binaryWriter.Write(treeChopped);
				binaryWriter.Write(manualConstructionCompleted);
				binaryWriter.Write(completedTutorials.Count);
				foreach (TutorialEnum completedTutorial in completedTutorials)
				{
					binaryWriter.Write((int)completedTutorial);
				}
			}
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.ReadSerializationMagic(binaryReader, stream, 84, 85, 84, "tutorial section");
				bool flag = binaryReader.ReadBoolean();
				bool flag2 = binaryReader.ReadBoolean();
				bool flag3 = binaryReader.ReadBoolean();
				int b = binaryReader.ReadInt32();
				bool flag4 = binaryReader.ReadBoolean();
				bool flag5 = binaryReader.ReadBoolean();
				bool flag6 = binaryReader.ReadBoolean();
				int num = binaryReader.ReadInt32();
				int length = Enum.GetValues(typeof(TutorialEnum)).Length;
				if (num < 0 || num > length || num > stream.Length - stream.Position)
				{
					throw new InvalidDataException("Invalid tutorial completion count.");
				}
				HashSet<TutorialEnum> hashSet = new HashSet<TutorialEnum>();
				for (int i = 0; i < num; i++)
				{
					int num2 = binaryReader.ReadInt32();
					if (!Enum.IsDefined(typeof(TutorialEnum), num2))
					{
						throw new InvalidDataException("Tutorial section contains an invalid tutorial ID.");
					}
					hashSet.Add((TutorialEnum)num2);
				}
				if (stream.Position != stream.Length)
				{
					throw new InvalidDataException("Tutorial section contains trailing data.");
				}
				promptHandled = flag;
				tutorialAccepted = flag2;
				tutorialStarted = flag3;
				markedBuildPlanCount = Mathf.Max(0, b);
				hasMarkedBuildPlan = markedBuildPlanCount > 0;
				firstBuildPlanPlaced = flag4;
				treeChopped = flag5;
				manualConstructionCompleted = flag6;
				secondBuildPlanReady = hasMarkedBuildPlan;
				completedTutorials.Clear();
				foreach (TutorialEnum item in hashSet)
				{
					completedTutorials.Add(item);
				}
				requestedTutorials.Clear();
				activeTutorial = null;
				lastAudioTutorial = null;
				SetVisible(visible: false);
			}
			if (tutorialStarted && tutorialAccepted)
			{
				ResumeTutorial();
			}
			yield break;
		}
	}
}
