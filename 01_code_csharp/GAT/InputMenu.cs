using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace GAT
{
	public sealed class InputMenu : MonoBehaviour
	{
		private readonly struct RebindDefinition
		{
			public readonly string label;

			public readonly string actionName;

			public RebindDefinition(string label, string actionName)
			{
				this.label = label;
				this.actionName = actionName;
			}
		}

		internal const string BindingOverridesKey = "GAT.Input.BindingOverrides";

		internal const string CommandBindingOverridesKey = "GAT.Input.CommandBindingOverrides";

		internal const string MouseSensitivityKey = "GAT.Input.MouseSensitivity";

		private const float MinMouseSensitivity = 0.02f;

		private const float MaxMouseSensitivity = 0.2f;

		private static readonly RebindDefinition[] RebindDefinitions = new RebindDefinition[6]
		{
			new RebindDefinition("Follow", "Follow"),
			new RebindDefinition("Interact", "Interact"),
			new RebindDefinition("Jump", "Jump"),
			new RebindDefinition("Primary", "Primary"),
			new RebindDefinition("Secondary", "Secondary"),
			new RebindDefinition("Alt", "ToolAlt")
		};

		[Header("Rebinding")]
		[SerializeField]
		private InputRebind rebindPrefab;

		[SerializeField]
		private Transform rebindContainer;

		[Header("Mouse")]
		[SerializeField]
		private Slider mouseSensitivity;

		[SerializeField]
		private TMP_Text mouseSensitivityCurrentValue;

		private readonly List<InputRebind> _rebindEntries = new List<InputRebind>();

		private readonly List<InputActionMap> _enabledActionMaps = new List<InputActionMap>();

		private InputActionRebindingExtensions.RebindingOperation _rebindOperation;

		private InputAction _rebindAction;

		private int _rebindBindingIndex = -1;

		private InputActionAsset _playerInputActions;

		private InputActionAsset _commandInputActions;

		private bool _inputActionsSuspended;

		private float _pendingMouseSensitivity;

		private bool _initialized;

		private bool _suppressCallbacks;

		private void Start()
		{
			Initialize();
		}

		private void OnEnable()
		{
			if (_initialized)
			{
				RefreshControls();
			}
		}

		private void OnDestroy()
		{
			CancelRebind(resetBinding: false);
			if (mouseSensitivity != null)
			{
				mouseSensitivity.onValueChanged.RemoveListener(OnMouseSensitivityChanged);
			}
		}

		private void Initialize()
		{
			if (_initialized)
			{
				RefreshControls();
				return;
			}
			_playerInputActions = ((World.playerController != null) ? World.playerController.InputActionsAsset : null);
			_commandInputActions = World.commandInputActions;
			if (_playerInputActions == null && _commandInputActions == null)
			{
				Debug.LogWarning("[InputMenu] Player input actions are not available.", this);
				return;
			}
			CreateRebindEntries();
			LoadCommandBindingOverrides();
			float defaultValue = ((World.playerController != null) ? World.playerController.MouseSensitivity : 0.1f);
			_pendingMouseSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("GAT.Input.MouseSensitivity", defaultValue), 0.02f, 0.2f);
			ApplyMouseSensitivity(_pendingMouseSensitivity);
			ConfigureMouseSensitivitySlider();
			RefreshControls();
			_initialized = true;
		}

		private void CreateRebindEntries()
		{
			if (rebindPrefab == null || rebindContainer == null)
			{
				return;
			}
			for (int i = 0; i < RebindDefinitions.Length; i++)
			{
				RebindDefinition rebindDefinition = RebindDefinitions[i];
				InputAction inputAction = GetInputActions(rebindDefinition.actionName)?.FindAction("User/" + rebindDefinition.actionName);
				if (inputAction == null)
				{
					Debug.LogWarning("[InputMenu] Input action '" + rebindDefinition.actionName + "' was not found.", this);
					continue;
				}
				int num = FindKeyboardMouseBinding(inputAction);
				if (num < 0)
				{
					Debug.LogWarning("[InputMenu] No rebindable keyboard or mouse binding was found for '" + rebindDefinition.actionName + "'.", this);
					continue;
				}
				InputRebind inputRebind = UnityEngine.Object.Instantiate(rebindPrefab, rebindContainer);
				inputRebind.Initialize(this, rebindDefinition.label, inputAction, num);
				_rebindEntries.Add(inputRebind);
			}
		}

		private static int FindKeyboardMouseBinding(InputAction action)
		{
			for (int i = 0; i < action.bindings.Count; i++)
			{
				InputBinding inputBinding = action.bindings[i];
				if (!inputBinding.isComposite && !inputBinding.isPartOfComposite && (inputBinding.path.StartsWith("<Keyboard>/", StringComparison.Ordinal) || inputBinding.path.StartsWith("<Mouse>/", StringComparison.Ordinal)))
				{
					return i;
				}
			}
			return -1;
		}

		private InputActionAsset GetInputActions(string actionName)
		{
			if (!(actionName == "Follow"))
			{
				return _playerInputActions;
			}
			return _commandInputActions;
		}

		internal void BeginRebind(InputRebind entry)
		{
			if (_initialized && !(entry == null) && entry.Action != null)
			{
				CancelRebind(resetBinding: false);
				World.promptUI?.ShowTextOnly("Press Any Button");
				_rebindAction = entry.Action;
				_rebindBindingIndex = entry.BindingIndex;
				SuspendInputActions();
				_rebindOperation = entry.Action.PerformInteractiveRebinding(entry.BindingIndex).WithExpectedControlType("Button").WithCancelingThrough("<Keyboard>/escape")
					.OnCancel((InputActionRebindingExtensions.RebindingOperation operation) =>
					{
						CompleteRebind(entry, canceled: true);
					})
					.OnComplete((InputActionRebindingExtensions.RebindingOperation operation) =>
					{
						CompleteRebind(entry, canceled: false);
					});
				_rebindOperation.Start();
			}
		}

		private void CompleteRebind(InputRebind entry, bool canceled)
		{
			if (canceled)
			{
				entry.Action.RemoveBindingOverride(entry.BindingIndex);
			}
			_rebindOperation?.Dispose();
			_rebindOperation = null;
			RestoreInputActions();
			_rebindAction = null;
			_rebindBindingIndex = -1;
			SaveBindingOverrides();
			entry.RefreshBinding();
			World.promptUI?.DismissTextOnly();
		}

		private void CancelRebind(bool resetBinding)
		{
			if (_rebindOperation != null)
			{
				_rebindOperation.Cancel();
				_rebindOperation.Dispose();
				_rebindOperation = null;
				if (resetBinding && _rebindAction != null && _rebindBindingIndex >= 0)
				{
					_rebindAction.RemoveBindingOverride(_rebindBindingIndex);
				}
				RestoreInputActions();
				_rebindAction = null;
				_rebindBindingIndex = -1;
				World.promptUI?.DismissTextOnly();
			}
		}

		private void SuspendInputActions()
		{
			_enabledActionMaps.Clear();
			SuspendInputActions(_playerInputActions);
			SuspendInputActions(_commandInputActions);
			_inputActionsSuspended = true;
		}

		private void SuspendInputActions(InputActionAsset inputActions)
		{
			if (inputActions == null)
			{
				return;
			}
			for (int i = 0; i < inputActions.actionMaps.Count; i++)
			{
				InputActionMap inputActionMap = inputActions.actionMaps[i];
				if (inputActionMap.enabled)
				{
					_enabledActionMaps.Add(inputActionMap);
					inputActionMap.Disable();
				}
			}
		}

		private void RestoreInputActions()
		{
			if (_inputActionsSuspended)
			{
				for (int i = 0; i < _enabledActionMaps.Count; i++)
				{
					_enabledActionMaps[i].Enable();
				}
				_enabledActionMaps.Clear();
				_inputActionsSuspended = false;
			}
		}

		public void ResetBindings()
		{
			if (!_initialized || (_playerInputActions == null && _commandInputActions == null))
			{
				return;
			}
			PromptUI promptUI = World.promptUI;
			if (promptUI == null)
			{
				ApplyResetBindings();
				return;
			}
			promptUI.Prompt(alert: false, "Reset all bindings?", (bool consent) =>
			{
				if (consent)
				{
					ApplyResetBindings();
				}
			});
		}

		private void ApplyResetBindings()
		{
			CancelRebind(resetBinding: true);
			_playerInputActions?.RemoveAllBindingOverrides();
			_commandInputActions?.RemoveAllBindingOverrides();
			SaveBindingOverrides();
			RefreshRebindEntries();
		}

		public void OnMouseSensitivityChanged(float value)
		{
			if (_initialized && !_suppressCallbacks)
			{
				_pendingMouseSensitivity = Mathf.Clamp(value, 0.02f, 0.2f);
				ApplyMouseSensitivity(_pendingMouseSensitivity);
				PlayerPrefs.SetFloat("GAT.Input.MouseSensitivity", _pendingMouseSensitivity);
				PlayerPrefs.Save();
				UpdateMouseSensitivityValue(_pendingMouseSensitivity);
			}
		}

		private void ConfigureMouseSensitivitySlider()
		{
			if (!(mouseSensitivity == null))
			{
				mouseSensitivity.minValue = 0.02f;
				mouseSensitivity.maxValue = 0.2f;
				mouseSensitivity.wholeNumbers = false;
				mouseSensitivity.onValueChanged.RemoveListener(OnMouseSensitivityChanged);
				mouseSensitivity.onValueChanged.AddListener(OnMouseSensitivityChanged);
			}
		}

		private void ApplyMouseSensitivity(float value)
		{
			World.playerController?.SetMouseSensitivity(value);
		}

		private void RefreshControls()
		{
			_suppressCallbacks = true;
			if (mouseSensitivity != null)
			{
				mouseSensitivity.SetValueWithoutNotify(_pendingMouseSensitivity);
			}
			UpdateMouseSensitivityValue(_pendingMouseSensitivity);
			_suppressCallbacks = false;
			RefreshRebindEntries();
		}

		private void UpdateMouseSensitivityValue(float value)
		{
			if (!(mouseSensitivityCurrentValue == null))
			{
				float t = Mathf.InverseLerp(0.02f, 0.2f, value);
				mouseSensitivityCurrentValue.text = $"{Mathf.RoundToInt(Mathf.Lerp(10f, 100f, t))}%";
			}
		}

		private void RefreshRebindEntries()
		{
			for (int i = 0; i < _rebindEntries.Count; i++)
			{
				if (_rebindEntries[i] != null)
				{
					_rebindEntries[i].RefreshBinding();
				}
			}
		}

		private void SaveBindingOverrides()
		{
			SaveBindingOverrides(_playerInputActions, "GAT.Input.BindingOverrides");
			SaveBindingOverrides(_commandInputActions, "GAT.Input.CommandBindingOverrides");
			PlayerPrefs.Save();
		}

		private void LoadCommandBindingOverrides()
		{
			if (!(_commandInputActions == null) && PlayerPrefs.HasKey("GAT.Input.CommandBindingOverrides"))
			{
				string text = PlayerPrefs.GetString("GAT.Input.CommandBindingOverrides", string.Empty);
				if (!string.IsNullOrEmpty(text))
				{
					_commandInputActions.LoadBindingOverridesFromJson(text);
				}
			}
		}

		private static void SaveBindingOverrides(InputActionAsset inputActions, string key)
		{
			if (inputActions != null)
			{
				PlayerPrefs.SetString(key, inputActions.SaveBindingOverridesAsJson());
			}
		}
	}
}
