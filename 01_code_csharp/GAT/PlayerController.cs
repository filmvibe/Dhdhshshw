using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace GAT
{
	public class PlayerController : MonoBehaviour, IWorldSerializationParticipant
	{
		private struct CarryRestore
		{
			public HandService.WorldCarryKind kind;

			public Handle handle;

			public RigidTransform rigid;
		}

		public enum SlowPlayerReasons
		{
			HEAVY_RIGID_TRANSFORM = 0
		}

		public enum ReasonToShowCursor
		{
			BUILD_PART_UI = 0,
			PROMPT_UI = 1,
			SLEEPING = 2,
			DEBUG_UI = 3,
			HEADPAT = 4,
			PAUSE_MENU = 5
		}

		public enum ReasonToDisableAllControls
		{
			KNOCKED_OUT = 0
		}

		private const string WorldSerializationSectionId = "player.state";

		[Header("Target")]
		[Header("Camera (FPS view)")]
		[SerializeField]
		private Vector3 headOffset = new Vector3(0f, 1.7f, 0f);

		[Range(0f, 5f)]
		[SerializeField]
		private int health = 5;

		[Header("Input")]
		[SerializeField]
		private float mouseSensitivity = 0.1f;

		[SerializeField]
		private float walkSpeed = 15f;

		[SerializeField]
		private float runSpeed = 20f;

		[SerializeField]
		private float crouchSpeed = 7.5f;

		[SerializeField]
		private float minPitch = -85f;

		[SerializeField]
		private float maxPitch = 85f;

		[SerializeField]
		private float longPressDuration = 0.3f;

		[SerializeField]
		private float reachDistance = 2.2f;

		[Min(0f)]
		[SerializeField]
		private float jumpHeight = 0.3f;

		[Min(0f)]
		[SerializeField]
		private float jumpInterval = 0.2f;

		[Header("Audio")]
		[SerializeField]
		private AudioGroup jumpAudioGroup;

		[Header("Possession")]
		[SerializeField]
		private Faction faction = Faction.PLAYER;

		[Header("Tools")]
		[SerializeField]
		private List<Tool> tools = new List<Tool>();

		[SerializeField]
		private HeadpatTool headpatTool;

		[SerializeField]
		private HandService handService;

		[Header("Map")]
		[SerializeField]
		private BuildPartManager buildPartManager;

		[Header("Pause Menu")]
		[SerializeField]
		private PauseMenuBook pauseMenuBookPrefab;

		[Header("Knocked Out")]
		[SerializeField]
		private Movie3D koMovie3D;

		[SerializeField]
		private AnimationCurve koDizzyStrength = AnimationCurve.Linear(0f, 0f, 1f, 1f);

		[SerializeField]
		private AnimationCurve koDizzyRadius = AnimationCurve.Linear(0f, 0f, 1f, 1f);

		[SerializeField]
		private AnimationCurve koDizzySpeed = AnimationCurve.Linear(0f, 0f, 1f, 1f);

		[SerializeField]
		private AnimationCurve koDizzyBlink = AnimationCurve.Linear(0f, 0f, 1f, 1f);

		[SerializeField]
		[Min(0f)]
		private float koDizzyAnimDuration = 8f;

		[SerializeField]
		[Min(0f)]
		private float koMovie3DDelay = 3f;

		[SerializeField]
		[Min(0f)]
		private float passOutHours = 8f;

		private Handle possessOnEnable = Handle.Null;

		private bool _hasLoadedCameraPose;

		private int _currentToolIndex = -1;

		private Handle _possessedHandle = Handle.Null;

		private Vector3 _cachedInstancePosition;

		private Vector3 _cachedInstanceForward = Vector3.forward;

		private FakeGATManager _subscribedFakeGATManager;

		private Vector2 _movementDirectionXZ;

		private Vector2 _moveInput;

		private bool _isSprinting;

		private bool _jumpRequested;

		private float _nextJumpTime;

		private bool carryingHeavy;

		private bool allowCyclingTools = true;

		private bool _toolPrimaryPressed;

		private bool _longPressTriggered;

		private bool _longPressDispatched;

		private float _toolPrimaryPressedTime;

		private bool _commandLockSecondaryPending;

		private bool _longPressSecondaryDispatched;

		private float _toolSecondaryPressedTime;

		private Tool _modalTool;

		private float yaw;

		private float pitch;

		private UserInput _input;

		private Coroutine _knockoutCoroutine;

		private bool _knockoutMovieFinished;

		private PauseMenuBook _pauseMenuBook;

		public static HandService hand
		{
			get
			{
				if (!(World.playerController != null))
				{
					return null;
				}
				return World.playerController.handService;
			}
		}

		public InputActionAsset InputActionsAsset => _input?.asset;

		public float MouseSensitivity => mouseSensitivity;

		public static bool IsTypingInInputField
		{
			get
			{
				GameObject gameObject = ((EventSystem.current != null) ? EventSystem.current.currentSelectedGameObject : null);
				TMP_InputField tMP_InputField = ((gameObject != null) ? gameObject.GetComponentInParent<TMP_InputField>() : null);
				if (tMP_InputField != null)
				{
					return tMP_InputField.isFocused;
				}
				return false;
			}
		}

		public static BoolLimitGroup<ReasonToShowCursor> showCursor { get; } = new BoolLimitGroup<ReasonToShowCursor>(_defaultValue: false, UpdateCursorVisibility);

		public static BoolLimitGroup<ReasonToDisableAllControls> disableAllControls { get; } = new BoolLimitGroup<ReasonToDisableAllControls>(_defaultValue: false);

		public float ReachDistance => reachDistance;

		public Tool CurrentTool
		{
			get
			{
				if (tools == null || _currentToolIndex < 0 || _currentToolIndex >= tools.Count)
				{
					return null;
				}
				return tools[_currentToolIndex];
			}
		}

		public IReadOnlyList<Tool> Tools => tools;

		public HeadpatTool HeadpatTool => headpatTool;

		public Tool ModalTool => _modalTool;

		public Handle PossessedHandle => _possessedHandle;

		public Vector3 CachedInstancePosition => _cachedInstancePosition;

		public Vector2 MovementDirectionXZ
		{
			get
			{
				if (!IsTypingInInputField && !IsPauseMenuOpen)
				{
					return _movementDirectionXZ;
				}
				return Vector2.zero;
			}
		}

		public BoolLimitGroup<SlowPlayerReasons> preventSprinting { get; private set; }

		public bool IsPossessing => !_possessedHandle.isNull;

		public bool IsKnockedOut => disableAllControls.Has(ReasonToDisableAllControls.KNOCKED_OUT);

		private bool IsPauseMenuOpen => _pauseMenuBook != null;

		private bool IsGrabLocked
		{
			get
			{
				if (handService != null)
				{
					return handService.IsGrabLocked;
				}
				return false;
			}
		}

		public float PossessedMovementSpeed
		{
			get
			{
				if (!IsKnockedOut && !IsPauseMenuOpen && !IsTypingInInputField)
				{
					if (!carryingHeavy)
					{
						if (!_isSprinting || (preventSprinting != null && preventSprinting.value))
						{
							return walkSpeed;
						}
						return runSpeed;
					}
					return crouchSpeed;
				}
				return 0f;
			}
		}

		public event Action<bool> onInteract;

		public event Action<bool> onLongPressInteract;

		public event Action<bool> onLongPressSecondary;

		public event Action onCommandLockClick;

		public event Action<Vector2> onLookPerformed;

		public event Action<Tool, Tool> onToolSelected;

		public event Action<Tool, Tool> onToolScrolled;

		public event Action onPauseMenuOpened;

		private void ResetInteractInput()
		{
			_toolPrimaryPressed = false;
			_longPressTriggered = false;
			_longPressDispatched = false;
		}

		private void ResetSecondaryInput()
		{
			_commandLockSecondaryPending = false;
			_longPressSecondaryDispatched = false;
		}

		private void CancelCommandLockSecondary()
		{
			if (_commandLockSecondaryPending && _longPressSecondaryDispatched)
			{
				onLongPressSecondary?.Invoke(obj: false);
			}
			ResetSecondaryInput();
		}

		public void SetAllowCyclingTools(bool allow)
		{
			allowCyclingTools = allow;
		}

		public void SetMouseSensitivity(float value)
		{
			mouseSensitivity = Mathf.Clamp(value, 0.02f, 0.2f);
		}

		public void SetModalTool(Tool tool)
		{
			_modalTool = tool;
		}

		public void ClearModalTool(Tool tool)
		{
			if ((object)_modalTool == tool)
			{
				_modalTool = null;
			}
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("player.state", this, 160, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		public void ClearCarriedStateForWorldLoad()
		{
			handService?.ClearForWorldLoad();
		}

		public void OnDamage(int damageTaken)
		{
			int num = health;
			health = Mathf.Max(0, health - damageTaken);
			if (health != num && health == 0)
			{
				BeginKnockout();
			}
		}

		public void ApplyPassOut()
		{
			WolfMama activeInstance = WolfMama.ActiveInstance;
			if (activeInstance != null)
			{
				TeleportTo(activeInstance.transform.position);
			}
			World.dayManager?.PassTime(passOutHours);
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				global::Tools.WriteSerializationMagic(binaryWriter, 80, 76, 89);
				binaryWriter.Write(possessOnEnable.stableIndex);
				binaryWriter.Write(yaw);
				binaryWriter.Write(pitch);
				int num = ((tools != null) ? tools.Count : 0);
				int value = ((num > 0) ? Mathf.Clamp(_currentToolIndex, 0, num - 1) : (-1));
				binaryWriter.Write(num);
				binaryWriter.Write(value);
				int num2 = ((handService != null) ? handService.WorldCarrySlotCount : 0);
				binaryWriter.Write(num2);
				for (int i = 0; i < num2; i++)
				{
					if (!handService.TryGetWorldCarryAssignment(i, out var assignment))
					{
						throw new InvalidDataException("Player carry slot could not be read.");
					}
					binaryWriter.Write((byte)assignment.kind);
					if (assignment.kind == HandService.WorldCarryKind.GATInstance)
					{
						if (World.gat == null || !World.gat.IsHandleValid(assignment.handle))
						{
							throw new InvalidDataException("Player carry slot contains an invalid GAT handle.");
						}
						binaryWriter.Write(assignment.handle.stableIndex);
					}
					else if (assignment.kind == HandService.WorldCarryKind.Rigid)
					{
						if (World.rigidTransformManager == null || !World.rigidTransformManager.TryGetManagedIndex(assignment.rigid, out var index))
						{
							throw new InvalidDataException("Player carry slot contains an unmanaged rigid.");
						}
						binaryWriter.Write(index);
					}
				}
			}
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
			{
				global::Tools.ReadSerializationMagic(binaryReader, stream, 80, 76, 89, "player section");
				ushort num = binaryReader.ReadUInt16();
				if (num != ushort.MaxValue)
				{
					Handle handle = new Handle
					{
						stableIndex = num
					};
					if (World.gat == null || !World.gat.IsHandleValid(handle))
					{
						throw new InvalidDataException("Player section contains an invalid possessed GAT handle.");
					}
					possessOnEnable = handle;
				}
				else
				{
					possessOnEnable = Handle.Null;
				}
				float f = binaryReader.ReadSingle();
				float num2 = binaryReader.ReadSingle();
				if (float.IsNaN(f) || float.IsInfinity(f) || float.IsNaN(num2) || float.IsInfinity(num2))
				{
					throw new InvalidDataException("Player section contains an invalid camera pose.");
				}
				yaw = f;
				pitch = Mathf.Clamp(num2, minPitch, maxPitch);
				_hasLoadedCameraPose = true;
				int num3 = binaryReader.ReadInt32();
				int num4 = binaryReader.ReadInt32();
				int num5 = ((tools != null) ? tools.Count : 0);
				if (num3 != num5 || num4 < -1 || num4 >= num5)
				{
					throw new InvalidDataException("Player tool configuration does not match the saved world.");
				}
				int num6 = binaryReader.ReadInt32();
				int num7 = ((handService != null) ? handService.WorldCarrySlotCount : 0);
				if (num6 < 0 || num6 != num7 || num6 > stream.Length - stream.Position)
				{
					throw new InvalidDataException("Player carry-slot configuration does not match the saved world.");
				}
				CarryRestore[] array = new CarryRestore[num6];
				for (int i = 0; i < num6; i++)
				{
					HandService.WorldCarryKind worldCarryKind = (HandService.WorldCarryKind)binaryReader.ReadByte();
					if (worldCarryKind != HandService.WorldCarryKind.Empty && worldCarryKind != HandService.WorldCarryKind.GATInstance && worldCarryKind != HandService.WorldCarryKind.Rigid)
					{
						throw new InvalidDataException("Player section contains an invalid carry kind.");
					}
					array[i] = new CarryRestore
					{
						kind = worldCarryKind,
						handle = Handle.Null
					};
					switch (worldCarryKind)
					{
					case HandService.WorldCarryKind.GATInstance:
					{
						ushort num8 = binaryReader.ReadUInt16();
						Handle handle2 = new Handle
						{
							stableIndex = num8
						};
						if (num8 == ushort.MaxValue || World.gat == null || !World.gat.IsHandleValid(handle2))
						{
							throw new InvalidDataException("Player section contains an invalid carried GAT handle.");
						}
						array[i].handle = handle2;
						break;
					}
					case HandService.WorldCarryKind.Rigid:
					{
						int index = binaryReader.ReadInt32();
						if (World.rigidTransformManager == null || !World.rigidTransformManager.TryGetManagedRigid(index, out var rigid))
						{
							throw new InvalidDataException("Player section contains an invalid carried rigid.");
						}
						array[i].rigid = rigid;
						break;
					}
					}
				}
				if (stream.Position != stream.Length)
				{
					throw new InvalidDataException("Player section contains trailing data.");
				}
				if (handService != null)
				{
					handService.ClearForWorldLoad();
					for (int j = 0; j < array.Length; j++)
					{
						CarryRestore carryRestore = array[j];
						if (!handService.RestoreWorldCarryAssignment(j, new HandService.WorldCarryAssignment
						{
							kind = carryRestore.kind,
							handle = carryRestore.handle,
							rigid = carryRestore.rigid
						}))
						{
							throw new InvalidDataException("Player carry slot could not be restored.");
						}
					}
				}
				if (num4 >= 0)
				{
					SelectTool(num4);
				}
				else
				{
					_currentToolIndex = -1;
				}
			}
			yield break;
		}

		private void Awake()
		{
			preventSprinting = new BoolLimitGroup<SlowPlayerReasons>(_defaultValue: false);
			if (tools == null)
			{
				return;
			}
			for (int i = 0; i < tools.Count; i++)
			{
				if (tools[i] != null)
				{
					tools[i].enabled = false;
				}
			}
			if (tools.Count > 0)
			{
				SelectTool(0);
			}
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged += UpdateGlobalPossessedIndex;
			}
			TrySubscribeToFakeGATManager();
			_input = new UserInput();
			List<InputDevice> list = new List<InputDevice>(2);
			if (Keyboard.current != null)
			{
				list.Add(Keyboard.current);
			}
			if (Mouse.current != null)
			{
				list.Add(Mouse.current);
			}
			_input.devices = list.ToArray();
			LoadSavedInputSettings();
			_input.User.Enable();
			_input.User.Move.performed += OnMovePerformed;
			_input.User.Move.canceled += OnMoveCanceled;
			_input.User.Look.performed += OnLookPerformed;
			_input.User.Jump.performed += OnJumpPerformed;
			_input.User.Sprint.performed += OnSprintPerformed;
			_input.User.Sprint.canceled += OnSprintCanceled;
			_input.User.Primary.started += OnToolPrimaryStarted;
			_input.User.Primary.canceled += OnToolPrimaryCanceled;
			_input.User.Interact.started += OnInteractStarted;
			_input.User.Interact.canceled += OnInteractCanceled;
			_input.User.Secondary.started += OnToolSecondaryStarted;
			_input.User.Secondary.canceled += OnToolSecondaryCanceled;
			_input.User.ToolAlt.performed += OnAltToolPerformed;
			_input.User.ScrollTool.performed += OnScrollToolPerformed;
			_input.User.QuickSave.performed += OnQuickSavePerformed;
			_input.User.QuickLoad.performed += OnQuickLoadPerformed;
			_input.User.ToggleIcons.performed += OnHintPerformed;
			_input.User.Pause.performed += OnPausePerformed;
			onToolSelected?.Invoke(null, CurrentTool);
			if (possessOnEnable != Handle.Null)
			{
				Possess(possessOnEnable);
			}
		}

		private void LoadSavedInputSettings()
		{
			if (PlayerPrefs.HasKey("GAT.Input.BindingOverrides"))
			{
				string text = PlayerPrefs.GetString("GAT.Input.BindingOverrides", string.Empty);
				if (!string.IsNullOrEmpty(text))
				{
					_input.asset.LoadBindingOverridesFromJson(text);
				}
			}
			if (PlayerPrefs.HasKey("GAT.Input.MouseSensitivity"))
			{
				mouseSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("GAT.Input.MouseSensitivity", mouseSensitivity), 0.02f, 0.2f);
			}
		}

		private void OnHintPerformed(InputAction.CallbackContext context)
		{
			if (!IsKnockedOut && !IsTypingInInputField && context.ReadValueAsButton())
			{
				ToggleHint();
			}
		}

		private void ToggleHint()
		{
			GATScreenIconsRenderFeature.ToggleVisibility();
		}

		private void OnPausePerformed(InputAction.CallbackContext context)
		{
			if (context.ReadValueAsButton())
			{
				TogglePauseMenu();
			}
		}

		private void TogglePauseMenu()
		{
			if (_pauseMenuBook != null)
			{
				if (_pauseMenuBook.IsClosing)
				{
					PreparePauseMenuState();
					_pauseMenuBook.Open();
					onPauseMenuOpened?.Invoke();
				}
				else
				{
					_pauseMenuBook.Close();
					RestorePlayerInputState();
				}
				return;
			}
			if (pauseMenuBookPrefab == null)
			{
				Debug.LogWarning("[PlayerController] Pause menu skipped because no PauseMenuBook prefab is assigned.");
				return;
			}
			Camera main = Camera.main;
			if (main == null)
			{
				Debug.LogWarning("[PlayerController] Pause menu skipped because no main camera is available.");
				return;
			}
			_pauseMenuBook = UnityEngine.Object.Instantiate(pauseMenuBookPrefab, main.transform, worldPositionStays: false);
			PreparePauseMenuState();
			_pauseMenuBook.Open();
			onPauseMenuOpened?.Invoke();
		}

		private void PreparePauseMenuState()
		{
			_moveInput = Vector2.zero;
			_movementDirectionXZ = Vector2.zero;
			_isSprinting = false;
			CancelCommandLockSecondary();
			ResetInteractInput();
			_modalTool?.Stop();
			if (CurrentTool != null && CurrentTool.isActiveAndEnabled)
			{
				CurrentTool.UseToolPrimary(started: false);
				CurrentTool.UseToolSecondary(started: false);
			}
		}

		private void RestorePlayerInputState()
		{
			_moveInput = _input.User.Move.ReadValue<Vector2>();
			_isSprinting = _input.User.Sprint.IsPressed();
			UpdateMovementDirection();
		}

		private void OnDisable()
		{
			CancelCommandLockSecondary();
			_modalTool?.Stop();
			StopKnockout();
			if (IsPossessing)
			{
				Unpossess();
			}
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged -= UpdateGlobalPossessedIndex;
			}
			UnsubscribeFromFakeGATManager();
			_input.User.Move.performed -= OnMovePerformed;
			_input.User.Move.canceled -= OnMoveCanceled;
			_input.User.Look.performed -= OnLookPerformed;
			_input.User.Jump.performed -= OnJumpPerformed;
			_input.User.Sprint.performed -= OnSprintPerformed;
			_input.User.Sprint.canceled -= OnSprintCanceled;
			_input.User.Primary.started -= OnToolPrimaryStarted;
			_input.User.Primary.canceled -= OnToolPrimaryCanceled;
			_input.User.Interact.started -= OnInteractStarted;
			_input.User.Interact.canceled -= OnInteractCanceled;
			_input.User.Secondary.started -= OnToolSecondaryStarted;
			_input.User.Secondary.canceled -= OnToolSecondaryCanceled;
			_input.User.ToolAlt.performed -= OnAltToolPerformed;
			_input.User.ScrollTool.performed -= OnScrollToolPerformed;
			_input.User.QuickSave.performed -= OnQuickSavePerformed;
			_input.User.QuickLoad.performed -= OnQuickLoadPerformed;
			_input.User.ToggleIcons.performed -= OnHintPerformed;
			_input.User.Pause.performed -= OnPausePerformed;
			_input.User.Disable();
			UnlockCursor();
			if (_pauseMenuBook != null)
			{
				UnityEngine.Object.Destroy(_pauseMenuBook.gameObject);
				_pauseMenuBook = null;
			}
		}

		private void UpdateGlobalPossessedIndex()
		{
			Shader.SetGlobalInt(Constants.possessedIndexID, (IsPossessing && (bool)World.gat) ? World.gat.ResolveHandle(_possessedHandle) : (-1));
		}

		private void OnApplicationFocus(bool hasFocus)
		{
			if (hasFocus && !showCursor.value)
			{
				LockCursor();
			}
			else
			{
				UnlockCursor();
			}
		}

		private void OnDestroy()
		{
			_input.Dispose();
		}

		public void Possess(Handle handle)
		{
			if (!(World.gat == null) && World.gat.IsHandleValid(handle))
			{
				if (IsPossessing)
				{
					Unpossess();
				}
				possessOnEnable = handle;
				bool hasLoadedCameraPose = _hasLoadedCameraPose;
				_possessedHandle = handle;
				Matrix4x4 matrix4x = World.gat.GetInstanceMatrixImmediate(handle) ?? Matrix4x4.identity;
				_cachedInstancePosition = matrix4x.GetColumn(3);
				_cachedInstanceForward = GetSafeForward(matrix4x.GetColumn(2));
				TrySubscribeToFakeGATManager();
				_subscribedFakeGATManager?.RegisterHandle(handle);
				OnFakeGATPositionsUpdated();
				_moveInput = _input.User.Move.ReadValue<Vector2>();
				_isSprinting = _input.User.Sprint.IsPressed();
				UpdateMovementDirection();
				World.gat.SetInstanceInfo(handle, new GATInstanceInfo(byte.MaxValue, faction, Vector2.zero, 0, 0, 15, 0));
				if (hasLoadedCameraPose)
				{
					pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
					_hasLoadedCameraPose = false;
				}
				else if (Camera.main != null)
				{
					Vector3 eulerAngles = Camera.main.transform.eulerAngles;
					yaw = eulerAngles.y;
					pitch = NormalizePitch(eulerAngles.x);
					World.gat.SetInstanceMatrix(handle, Camera.main.transform.localToWorldMatrix, movementEnabled: true, collisionEnabled: true, rigidPushEnabled: true);
				}
				UpdateGlobalPossessedIndex();
			}
		}

		public bool TeleportTo(Vector3 position, Vector3? cameraForward = null)
		{
			if (!IsPossessing || World.gat == null)
			{
				return false;
			}
			Quaternion q = (cameraForward.HasValue ? global::Tools.SafeLookRotation(cameraForward.Value, Vector3.up) : Quaternion.identity);
			Matrix4x4 matrix = (cameraForward.HasValue ? Matrix4x4.TRS(position, q, Vector3.one) : Matrix4x4.TRS(_cachedInstancePosition, Quaternion.LookRotation(_cachedInstanceForward), Vector3.one));
			matrix.SetColumn(3, new Vector4(position.x, position.y, position.z, 1f));
			if (!World.gat.SetInstanceMatrix(_possessedHandle, matrix, movementEnabled: true, collisionEnabled: true, rigidPushEnabled: true))
			{
				return false;
			}
			_cachedInstancePosition = position;
			_cachedInstanceForward = GetSafeForward(matrix.GetColumn(2));
			if (cameraForward.HasValue)
			{
				Vector3 eulerAngles = q.eulerAngles;
				yaw = eulerAngles.y;
				pitch = Mathf.Clamp(NormalizePitch(eulerAngles.x), minPitch, maxPitch);
			}
			World.fakeGATManager?.SetImmediatePose(_possessedHandle, position, matrix.GetColumn(2), matrix.GetColumn(1));
			return true;
		}

		public void Unpossess()
		{
			if (IsPossessing && !(World.gat == null))
			{
				World.gat.SetInstanceInfo(_possessedHandle, new GATInstanceInfo(byte.MaxValue, Faction.UNUSED_1, Vector2.zero, 0, 0, 15, 0));
				_subscribedFakeGATManager?.UnregisterHandle(_possessedHandle);
				ClearPossessionState();
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (_possessedHandle == handle)
			{
				_subscribedFakeGATManager?.UnregisterHandle(handle);
				ClearPossessionState();
			}
		}

		private void ClearPossessionState()
		{
			_possessedHandle = Handle.Null;
			_moveInput = Vector2.zero;
			_isSprinting = false;
			_jumpRequested = false;
			_movementDirectionXZ = Vector2.zero;
			_cachedInstancePosition = Vector3.zero;
			_cachedInstanceForward = Vector3.forward;
		}

		private void Update()
		{
			TrySubscribeToFakeGATManager();
			if (IsKnockedOut || IsPauseMenuOpen || !IsPossessing || World.gat == null)
			{
				return;
			}
			Keyboard current = Keyboard.current;
			if (current != null && current.escapeKey.wasPressedThisFrame)
			{
				UnlockCursor();
			}
			else if (!showCursor.value && Cursor.lockState != CursorLockMode.Locked)
			{
				Mouse current2 = Mouse.current;
				if (current2 != null && current2.leftButton.wasPressedThisFrame)
				{
					LockCursor();
				}
			}
			UpdateCameraTransform();
			TryDispatchJump();
			UpdateToolPrimaryLongPress();
			UpdateToolSecondaryLongPress();
			PollToolSelectionKeys();
		}

		private void UpdateCameraTransform()
		{
			if (!(Camera.main == null))
			{
				Camera.main.transform.position = _cachedInstancePosition + headOffset;
				Camera.main.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
			}
		}

		private void TrySubscribeToFakeGATManager()
		{
			FakeGATManager fakeGATManager = World.fakeGATManager;
			if (_subscribedFakeGATManager == fakeGATManager)
			{
				return;
			}
			UnsubscribeFromFakeGATManager();
			if (!(fakeGATManager == null))
			{
				_subscribedFakeGATManager = fakeGATManager;
				_subscribedFakeGATManager.onPositionsUpdated += OnFakeGATPositionsUpdated;
				if (IsPossessing)
				{
					_subscribedFakeGATManager.RegisterHandle(_possessedHandle);
				}
			}
		}

		private void UnsubscribeFromFakeGATManager()
		{
			if (!(_subscribedFakeGATManager == null))
			{
				_subscribedFakeGATManager.onPositionsUpdated -= OnFakeGATPositionsUpdated;
				_subscribedFakeGATManager = null;
			}
		}

		private void OnFakeGATPositionsUpdated()
		{
			if (IsPossessing && !(_subscribedFakeGATManager == null))
			{
				if (_subscribedFakeGATManager.TryGetPosition(_possessedHandle.stableIndex, out var position))
				{
					_cachedInstancePosition = position;
				}
				if (_subscribedFakeGATManager.TryGetForward(_possessedHandle.stableIndex, out var forward))
				{
					_cachedInstanceForward = forward;
				}
			}
		}

		private static Vector3 GetSafeForward(Vector3 forward)
		{
			if (!(forward.sqrMagnitude > 1E-06f))
			{
				return Vector3.forward;
			}
			return forward.normalized;
		}

		public void SetCarryingHeavy(bool value)
		{
			carryingHeavy = value;
		}

		private void UpdateMovementDirection()
		{
			if (!IsPossessing)
			{
				_movementDirectionXZ = Vector2.zero;
				return;
			}
			Vector2 movementDirectionXZ = Vector2.zero;
			if (_moveInput.sqrMagnitude > 0.0001f)
			{
				float f = yaw * (MathF.PI / 180f);
				Vector3 vector = new Vector3(Mathf.Sin(f), 0f, Mathf.Cos(f));
				Vector3 vector2 = new Vector3(vector.z, 0f, 0f - vector.x);
				Vector3 vector3 = vector * _moveInput.y + vector2 * _moveInput.x;
				if (vector3.sqrMagnitude > 0.0001f)
				{
					vector3.Normalize();
					movementDirectionXZ = new Vector2(vector3.x, vector3.z);
				}
			}
			_movementDirectionXZ = movementDirectionXZ;
		}

		private void OnMovePerformed(InputAction.CallbackContext ctx)
		{
			if (IsKnockedOut || IsPauseMenuOpen || IsTypingInInputField)
			{
				_moveInput = Vector2.zero;
				UpdateMovementDirection();
			}
			else
			{
				_moveInput = ctx.ReadValue<Vector2>();
				UpdateMovementDirection();
			}
		}

		private void OnMoveCanceled(InputAction.CallbackContext ctx)
		{
			_moveInput = Vector2.zero;
			UpdateMovementDirection();
		}

		private void OnJumpPerformed(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen && !IsTypingInInputField && IsPossessing && !(Time.time < _nextJumpTime))
			{
				_jumpRequested = true;
				_nextJumpTime = Time.time + Mathf.Max(0f, jumpInterval);
			}
		}

		private void TryDispatchJump()
		{
			if (_jumpRequested && !(World.gat == null))
			{
				float jumpVelocity = Mathf.Sqrt(19.62f * Mathf.Max(0f, jumpHeight));
				if (World.gatUtilities != null && World.gatUtilities.TryDispatchPlayerJump(_possessedHandle, jumpVelocity, OnJumped))
				{
					_jumpRequested = false;
				}
			}
		}

		private void OnJumped()
		{
			if (IsPossessing && !IsKnockedOut && !(jumpAudioGroup == null) && !(World.soundManager == null))
			{
				World.soundManager.PlayAudioGroup(jumpAudioGroup);
			}
		}

		private void OnLookPerformed(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen && !IsTypingInInputField && Cursor.lockState == CursorLockMode.Locked)
			{
				Vector2 obj = ctx.ReadValue<Vector2>() * mouseSensitivity;
				onLookPerformed?.Invoke(obj);
				yaw += obj.x;
				pitch = Mathf.Clamp(pitch - obj.y, minPitch, maxPitch);
				UpdateMovementDirection();
			}
		}

		private void OnSprintPerformed(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen && !IsTypingInInputField)
			{
				_isSprinting = true;
			}
		}

		private void OnSprintCanceled(InputAction.CallbackContext ctx)
		{
			_isSprinting = false;
		}

		private void OnToolPrimaryStarted(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen && !IsTypingInInputField)
			{
				if (_modalTool != null && _modalTool.isActiveAndEnabled)
				{
					_modalTool.UseToolPrimary(started: true);
				}
				else if (IsGrabLocked)
				{
					handService.UseHandPrimary(started: true);
				}
				else if (!showCursor.value && CurrentTool != null && CurrentTool.isActiveAndEnabled)
				{
					CurrentTool.UseToolPrimary(started: true);
				}
			}
		}

		private void OnToolPrimaryCanceled(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen)
			{
				if (_modalTool != null && _modalTool.isActiveAndEnabled)
				{
					_modalTool.UseToolPrimary(started: false);
				}
				else if (IsGrabLocked)
				{
					handService.UseHandPrimary(started: false);
				}
				else if (CurrentTool != null && CurrentTool.isActiveAndEnabled)
				{
					CurrentTool.UseToolPrimary(started: false);
				}
			}
		}

		private void OnInteractStarted(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen)
			{
				ResetInteractInput();
				if (!IsTypingInInputField)
				{
					_toolPrimaryPressed = true;
					_toolPrimaryPressedTime = Time.unscaledTime;
				}
			}
		}

		private void OnInteractCanceled(InputAction.CallbackContext ctx)
		{
			if (IsKnockedOut)
			{
				ResetInteractInput();
			}
			else
			{
				if (!_toolPrimaryPressed)
				{
					return;
				}
				if (IsTypingInInputField)
				{
					if (_longPressTriggered && _longPressDispatched)
					{
						onLongPressInteract?.Invoke(obj: false);
					}
					ResetInteractInput();
					return;
				}
				if (_longPressTriggered)
				{
					if (_longPressDispatched)
					{
						onLongPressInteract?.Invoke(obj: false);
					}
				}
				else
				{
					onInteract?.Invoke(obj: true);
					onInteract?.Invoke(obj: false);
				}
				ResetInteractInput();
			}
		}

		private void UpdateToolPrimaryLongPress()
		{
			if (!IsPauseMenuOpen && !IsTypingInInputField && _toolPrimaryPressed && !_longPressTriggered && !(Time.unscaledTime - _toolPrimaryPressedTime < Mathf.Max(0f, longPressDuration)))
			{
				_longPressTriggered = true;
				if (!(_modalTool != null) || !_modalTool.isActiveAndEnabled)
				{
					_longPressDispatched = true;
					onLongPressInteract?.Invoke(obj: true);
				}
			}
		}

		private void OnToolSecondaryStarted(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen && !IsTypingInInputField && !IsGrabLocked && !showCursor.value)
			{
				CommandService commandService = World.commandService;
				if ((object)commandService != null && commandService.CanStartCommandLockSelection())
				{
					_commandLockSecondaryPending = true;
					_longPressSecondaryDispatched = false;
					_toolSecondaryPressedTime = Time.unscaledTime;
				}
				else if (CurrentTool != null && CurrentTool.isActiveAndEnabled)
				{
					CurrentTool.UseToolSecondary(started: true);
				}
			}
		}

		private void OnToolSecondaryCanceled(InputAction.CallbackContext ctx)
		{
			if (_commandLockSecondaryPending)
			{
				if (!_longPressSecondaryDispatched && !IsTypingInInputField)
				{
					onCommandLockClick?.Invoke();
				}
				CancelCommandLockSecondary();
			}
			else if (!IsKnockedOut && !IsPauseMenuOpen && !IsGrabLocked && CurrentTool != null && CurrentTool.isActiveAndEnabled)
			{
				CurrentTool.UseToolSecondary(started: false);
			}
		}

		private void UpdateToolSecondaryLongPress()
		{
			if (!IsPauseMenuOpen && !IsTypingInInputField && _commandLockSecondaryPending && !_longPressSecondaryDispatched && !(Time.unscaledTime - _toolSecondaryPressedTime < Mathf.Max(0f, longPressDuration)))
			{
				_longPressSecondaryDispatched = true;
				onLongPressSecondary?.Invoke(obj: true);
			}
		}

		private void OnAltToolPerformed(InputAction.CallbackContext ctx)
		{
			if (!IsKnockedOut && !IsPauseMenuOpen && !IsTypingInInputField && !IsGrabLocked && !showCursor.value && CurrentTool != null && CurrentTool.isActiveAndEnabled)
			{
				CurrentTool.OnAltToolKey();
			}
		}

		private void OnScrollToolPerformed(InputAction.CallbackContext ctx)
		{
			if (IsKnockedOut || IsPauseMenuOpen || IsTypingInInputField || !allowCyclingTools || showCursor.value || tools == null || tools.Count == 0)
			{
				return;
			}
			float num = ctx.ReadValue<float>();
			if (!Mathf.Approximately(num, 0f))
			{
				int num2 = ((num > 0f) ? 1 : (-1));
				int num3 = (_currentToolIndex + num2 + tools.Count) % tools.Count;
				Tool currentTool = CurrentTool;
				if (num3 != _currentToolIndex)
				{
					SelectTool(num3);
					onToolScrolled?.Invoke(currentTool, CurrentTool);
				}
			}
		}

		private void OnQuickSavePerformed(InputAction.CallbackContext ctx)
		{
			if (IsKnockedOut || IsTypingInInputField)
			{
				return;
			}
			WorldSerializer worldSerializer = World.worldSerializer;
			if (worldSerializer == null)
			{
				Debug.LogWarning("[PlayerController] Quick save skipped because no WorldSerializer is active.");
				return;
			}
			worldSerializer.Save("test", (bool success) =>
			{
				Debug.Log(success ? "[PlayerController] Quick save completed: test" : "[PlayerController] Quick save failed: test");
			});
		}

		private void OnQuickLoadPerformed(InputAction.CallbackContext ctx)
		{
			if (IsKnockedOut || IsTypingInInputField)
			{
				return;
			}
			WorldSerializer worldSerializer = World.worldSerializer;
			if (worldSerializer == null)
			{
				Debug.LogWarning("[PlayerController] Quick load skipped because no WorldSerializer is active.");
				return;
			}
			worldSerializer.Load("test", (bool success) =>
			{
				Debug.Log(success ? "[PlayerController] Quick load completed: test" : "[PlayerController] Quick load failed: test");
			});
		}

		private void PollToolSelectionKeys()
		{
			if (IsKnockedOut || IsTypingInInputField || !allowCyclingTools || IsGrabLocked || tools == null || tools.Count == 0)
			{
				return;
			}
			Keyboard current = Keyboard.current;
			if (current != null)
			{
				int num = -1;
				if (current.digit1Key.wasPressedThisFrame)
				{
					num = 0;
				}
				else if (current.digit2Key.wasPressedThisFrame)
				{
					num = 1;
				}
				else if (current.digit3Key.wasPressedThisFrame)
				{
					num = 2;
				}
				else if (current.digit4Key.wasPressedThisFrame)
				{
					num = 3;
				}
				else if (current.digit5Key.wasPressedThisFrame)
				{
					num = 4;
				}
				else if (current.digit6Key.wasPressedThisFrame)
				{
					num = 5;
				}
				else if (current.digit7Key.wasPressedThisFrame)
				{
					num = 6;
				}
				else if (current.digit8Key.wasPressedThisFrame)
				{
					num = 7;
				}
				else if (current.digit9Key.wasPressedThisFrame)
				{
					num = 8;
				}
				if (num >= 0 && num < tools.Count && num != _currentToolIndex)
				{
					SelectTool(num);
				}
			}
		}

		private void SelectTool(int next)
		{
			if (tools != null && next >= 0 && next < tools.Count && next != _currentToolIndex)
			{
				Tool currentTool = CurrentTool;
				if (currentTool != null)
				{
					currentTool.enabled = false;
				}
				_currentToolIndex = next;
				Tool currentTool2 = CurrentTool;
				if (currentTool2 != null)
				{
					currentTool2.enabled = true;
				}
				onToolSelected?.Invoke(currentTool, currentTool2);
			}
		}

		private static float NormalizePitch(float eulerX)
		{
			if (!(eulerX > 180f))
			{
				return eulerX;
			}
			return eulerX - 360f;
		}

		private void BeginKnockout()
		{
			if (_knockoutCoroutine == null)
			{
				CancelCommandLockSecondary();
				_modalTool?.Stop();
				if (_longPressTriggered && _longPressDispatched)
				{
					onLongPressInteract?.Invoke(obj: false);
				}
				if (CurrentTool != null && CurrentTool.isActiveAndEnabled)
				{
					CurrentTool.UseToolPrimary(started: false);
					CurrentTool.UseToolSecondary(started: false);
				}
				disableAllControls.Add(ReasonToDisableAllControls.KNOCKED_OUT);
				_moveInput = Vector2.zero;
				_movementDirectionXZ = Vector2.zero;
				_isSprinting = false;
				ResetInteractInput();
				_knockoutMovieFinished = false;
				_knockoutCoroutine = StartCoroutine(KnockoutRoutine());
			}
		}

		private IEnumerator KnockoutRoutine()
		{
			float elapsed = 0f;
			bool movieStarted = false;
			float dizzyDuration = Mathf.Max(0f, koDizzyAnimDuration);
			float movieDelay = Mathf.Max(0f, koMovie3DDelay);
			while (!movieStarted || !_knockoutMovieFinished)
			{
				float time = ((dizzyDuration <= 0f) ? 1f : Mathf.Clamp01(elapsed / dizzyDuration));
				DizzyRenderFeature.Enable(koDizzyStrength.Evaluate(time), koDizzyRadius.Evaluate(time), koDizzySpeed.Evaluate(time), elapsed, koDizzyBlink.Evaluate(time));
				if (!movieStarted && elapsed >= movieDelay)
				{
					movieStarted = true;
					ApplyPassOut();
					Movie3DManager movie3DManager = World.movie3DManager;
					if (movie3DManager == null)
					{
						_knockoutMovieFinished = true;
					}
					else
					{
						movie3DManager.PlayMovie(koMovie3D, OnKnockoutMovieFinished);
					}
				}
				if (movieStarted && _knockoutMovieFinished)
				{
					break;
				}
				elapsed += Time.deltaTime;
				yield return null;
			}
			DizzyRenderFeature.Disable();
			disableAllControls.Remove(ReasonToDisableAllControls.KNOCKED_OUT);
			_knockoutCoroutine = null;
		}

		private void OnKnockoutMovieFinished()
		{
			_knockoutMovieFinished = true;
		}

		private void StopKnockout()
		{
			if (_knockoutCoroutine != null)
			{
				StopCoroutine(_knockoutCoroutine);
				_knockoutCoroutine = null;
			}
			_knockoutMovieFinished = true;
			DizzyRenderFeature.Disable();
			disableAllControls.Remove(ReasonToDisableAllControls.KNOCKED_OUT);
		}

		private static void LockCursor()
		{
			Cursor.lockState = CursorLockMode.Locked;
			Cursor.visible = false;
		}

		private static void UnlockCursor()
		{
			Cursor.lockState = CursorLockMode.None;
			Cursor.visible = true;
		}

		private static void UpdateCursorVisibility()
		{
			if (showCursor.value)
			{
				UnlockCursor();
			}
			else
			{
				LockCursor();
			}
		}
	}
}
