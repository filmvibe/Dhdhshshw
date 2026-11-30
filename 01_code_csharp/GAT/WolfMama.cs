using System;
using UnityEngine;

namespace GAT
{
	[DisallowMultipleComponent]
	[RequireComponent(typeof(Animator))]
	[RequireComponent(typeof(RigidTransform))]
	public sealed class WolfMama : MonoBehaviour, IPlayerCarriable
	{
		private const string CarryIdleAnimation = "standing_to_carry";

		private const string LocomotionAnimation = "locomotion";

		private const string HolsterAnimation = "holster_idle1";

		private const string AlreadyCarriedAnimation = "already_carried";

		private const float TemporaryLookDuration = 5f;

		private const float AnimationTransitionDuration = 0.1f;

		private static readonly int ForwardAnimationParameter = Animator.StringToHash("forward");

		private static readonly int MirrorBodyAnimationParameter = Animator.StringToHash("mirrorBody");

		private static readonly int DisableMovementParameter = Animator.StringToHash("disableMovement");

		[SerializeField]
		private bool allowFollow;

		[SerializeField]
		private bool angry;

		[SerializeField]
		[Min(0f)]
		private int ragePoints;

		[SerializeField]
		[Min(0.0001f)]
		private float velocityAnimForwardMax = 1f;

		[SerializeField]
		[Min(0f)]
		private float idleTimerMin = 5f;

		[SerializeField]
		[Min(0f)]
		private float idleTimerMax = 10f;

		[SerializeField]
		private BodyStateIdleAnimations[] idleAnimations = CreateIdleAnimationSets();

		[SerializeField]
		private CharacterVoice mouth;

		[SerializeField]
		private FaceAnimations eyes;

		[SerializeField]
		private AudioVoiceLine[] woahLines = Array.Empty<AudioVoiceLine>();

		[SerializeField]
		private AudioVoiceLine[] sensualLines = Array.Empty<AudioVoiceLine>();

		[SerializeField]
		private Texture angryPupilTexture;

		private Handle _fakeGATHandle = Handle.Null;

		private FakeGATManager _manager;

		private Animator _animator;

		private RigidTransform _rigidTransform;

		private WolfMamaProtectBehavior _protectBehavior;

		private BodyState _bodyState = BodyState.STANDING;

		private float _idleTimer;

		private bool _temporaryLookOverride;

		private bool _angryBeforeTemporaryLook;

		public static WolfMama ActiveInstance { get; private set; }

		public Vector3 transformForward { get; private set; }

		public bool AllowFollow => allowFollow;

		public int RagePoints => ragePoints;

		public Handle FakeGATHandle => _fakeGATHandle;

		public float MovementAlpha => 1f - Mathf.Clamp01(_animator.GetFloat(DisableMovementParameter));

		public static event Action<WolfMama> onAllowFollowChanged;

		public void PlayLine(AudioVoiceLine line)
		{
			mouth?.PlayLine(line);
		}

		private void Awake()
		{
			ActiveInstance = this;
			_animator = GetComponent<Animator>();
			_rigidTransform = GetComponent<RigidTransform>();
			_protectBehavior = GetComponent<WolfMamaProtectBehavior>();
			transformForward = base.transform.forward;
			EnsureIdleAnimations();
			ResetIdleTimer();
		}

		private void OnEnable()
		{
			SetDefaultBlendshapes();
			ResetIdleTimer();
			EnsureFakeGAT();
			SubscribeToGAT();
			UpdateGlobalPhysicalIndex();
			RefreshFollowScreenIcon();
		}

		private void SetDefaultBlendshapes()
		{
			if (eyes == null)
			{
				eyes = GetComponentInChildren<FaceAnimations>(includeInactive: true);
			}
			mouth?.SetDefaulMouthtBlendshape(angry ? "~" : string.Empty);
			eyes?.SetDefaultEyeBlendshape(angry ? "eyes_angry" : string.Empty);
			eyes?.SetPupilTexture(angry ? angryPupilTexture : null);
		}

		private void Start()
		{
			EnsureFakeGAT();
			SubscribeToGAT();
			UpdateGlobalPhysicalIndex();
		}

		private void Update()
		{
			UpdateTemporaryLookAngryState();
			UpdateIdleTimer();
			if (!(_animator == null) && !(_manager == null) && !_fakeGATHandle.isNull && !(velocityAnimForwardMax <= 0f) && _animator.GetCurrentAnimatorStateInfo(0).IsName("locomotion") && _manager.TryGetVelocity(_fakeGATHandle.stableIndex, out var velocity))
			{
				float value = Mathf.Clamp(Vector3.Dot(velocity, base.transform.forward) / velocityAnimForwardMax, -1f, 1f);
				_animator.SetFloat(ForwardAnimationParameter, value);
			}
		}

		private void LateUpdate()
		{
			if (!(_rigidTransform == null) && !_rigidTransform.IsCarried)
			{
				Vector3 vector = Vector3.ProjectOnPlane(transformForward, Vector3.up);
				if (vector.sqrMagnitude <= 1E-06f)
				{
					vector = Vector3.ProjectOnPlane(_rigidTransform.transform.forward, Vector3.up);
				}
				if (!(vector.sqrMagnitude <= 1E-06f))
				{
					_rigidTransform.SetRotation(Quaternion.LookRotation(vector.normalized, Vector3.up));
				}
			}
		}

		public void LerpTransformForward(Vector3 targetForward, float rotationSpeed)
		{
			Vector3 vector = Vector3.ProjectOnPlane(targetForward, Vector3.up);
			if (!(vector.sqrMagnitude <= 1E-06f))
			{
				float t = 1f - Mathf.Exp((0f - Mathf.Max(0f, rotationSpeed)) * Time.deltaTime);
				transformForward = Vector3.Lerp(transformForward, vector.normalized, t);
			}
		}

		private void OnDisable()
		{
			RestoreTemporaryLookAngryState();
			SetFollowScreenIcon(ScreenIcon.NONE);
			UnsubscribeFromGAT();
			Shader.SetGlobalInt(Constants.wolfMamaIndexID, -1);
			if (ActiveInstance == this)
			{
				ActiveInstance = null;
			}
			if (_rigidTransform != null && _rigidTransform.FakeGATHandle == _fakeGATHandle)
			{
				_rigidTransform.SetFakeGATHandle(Handle.Null);
			}
			if (!(_manager == null))
			{
				_manager.onPositionsUpdated -= OnPositionsUpdated;
				_manager.DeleteFakeGAT(_fakeGATHandle);
				_manager = null;
				_fakeGATHandle = Handle.Null;
			}
		}

		private void SubscribeToGAT()
		{
			if (!(World.gat == null))
			{
				World.gat.onGATInstanceLayoutChanged -= UpdateGlobalPhysicalIndex;
				World.gat.onGATInstanceLayoutChanged += UpdateGlobalPhysicalIndex;
			}
		}

		private void UnsubscribeFromGAT()
		{
			if (World.gat != null)
			{
				World.gat.onGATInstanceLayoutChanged -= UpdateGlobalPhysicalIndex;
			}
		}

		private void UpdateGlobalPhysicalIndex()
		{
			Shader.SetGlobalInt(Constants.wolfMamaIndexID, GetHandlePhysicalIndex());
		}

		public bool TryGetHandle(out Handle handle)
		{
			handle = _fakeGATHandle;
			if (!handle.isNull && World.gat != null)
			{
				return World.gat.IsHandleValid(handle);
			}
			return false;
		}

		public static int GetHandlePhysicalIndex()
		{
			WolfMama activeInstance = ActiveInstance;
			if (activeInstance == null || !activeInstance.TryGetHandle(out var handle))
			{
				return -1;
			}
			ushort num = World.gat.ResolveHandle(handle);
			if (num != ushort.MaxValue)
			{
				return num;
			}
			return -1;
		}

		public void SetFollowScreenIcon(ScreenIcon icon)
		{
			if (TryGetHandle(out var handle))
			{
				World.gatUtilities?.SetInstancesScreenIconIndex(new Handle[1] { handle }, icon);
			}
		}

		public void RefreshFollowScreenIcon()
		{
			RevokeTemporaryLook();
			SetFollowScreenIcon((!allowFollow) ? ScreenIcon.LOCKED : ScreenIcon.NONE);
		}

		public void LookAtTemporary(Handle handle)
		{
			if (eyes == null || eyes.temporaryGATTargetActive)
			{
				return;
			}
			eyes.SetTemporaryGATTarget(handle, 5f);
			if (eyes.temporaryGATTargetActive)
			{
				if (!_temporaryLookOverride)
				{
					_angryBeforeTemporaryLook = angry;
				}
				_temporaryLookOverride = true;
				angry = false;
				SetDefaultBlendshapes();
			}
		}

		private void RevokeTemporaryLook()
		{
			eyes?.RevokeGATTarget();
			RestoreTemporaryLookAngryState();
		}

		public void CancelTemporaryLook()
		{
			RevokeTemporaryLook();
		}

		private void UpdateTemporaryLookAngryState()
		{
			if (_temporaryLookOverride && (eyes == null || !eyes.temporaryGATTargetActive))
			{
				RestoreTemporaryLookAngryState();
			}
		}

		private void RestoreTemporaryLookAngryState()
		{
			if (_temporaryLookOverride)
			{
				angry = _angryBeforeTemporaryLook;
				_temporaryLookOverride = false;
				SetDefaultBlendshapes();
			}
		}

		private void EnsureFakeGAT()
		{
			if (!_fakeGATHandle.isNull)
			{
				return;
			}
			_manager = World.fakeGATManager;
			if (_manager == null)
			{
				Debug.LogError("[WolfMama] A FakeGATManager is required.", this);
				return;
			}
			_fakeGATHandle = _manager.CreateFakeGAT(base.transform.localToWorldMatrix, OnFakeGATCreated);
			if (_fakeGATHandle.isNull)
			{
				_manager = null;
				return;
			}
			RefreshFollowScreenIcon();
			_rigidTransform.SetFakeGATHandle(_fakeGATHandle);
			_manager.onPositionsUpdated += OnPositionsUpdated;
			OnPositionsUpdated();
		}

		private void OnFakeGATCreated(Handle handle)
		{
			if (handle == _fakeGATHandle)
			{
				RefreshFollowScreenIcon();
			}
		}

		private void OnPositionsUpdated()
		{
			if (_manager == null || _fakeGATHandle.isNull || _rigidTransform == null || _rigidTransform.IsCarried)
			{
				return;
			}
			if (_manager.TryGetPosition(_fakeGATHandle.stableIndex, out var position))
			{
				_rigidTransform.SetPosition(position);
			}
			if (_manager.TryGetForward(_fakeGATHandle.stableIndex, out var forward) && _manager.TryGetUp(_fakeGATHandle.stableIndex, out var up))
			{
				Vector3 planeNormal = ((up.sqrMagnitude > 1E-06f) ? up.normalized : Vector3.up);
				Vector3 vector = Vector3.ProjectOnPlane(forward, planeNormal);
				if (vector.sqrMagnitude > 1E-06f)
				{
					transformForward = Vector3.Lerp(transformForward, vector.normalized, MovementAlpha);
				}
			}
		}

		public void OnPlayerGrabbed()
		{
			RevokeTemporaryLook();
			if (_protectBehavior != null)
			{
				_protectBehavior.enabled = false;
			}
			PlayAnimation("standing_to_carry", BodyState.CARRIED);
		}

		public void OnPlayerDropped()
		{
			if (_protectBehavior != null)
			{
				_protectBehavior.enabled = true;
			}
			PlayAnimation("locomotion", BodyState.STANDING);
		}

		public void OnHolstered(bool rightSide)
		{
			_animator.SetBool(MirrorBodyAnimationParameter, rightSide);
			PlayAnimation("holster_idle1", BodyState.HOLSTERED);
		}

		public void OnUnholstered()
		{
			PlayAnimation("already_carried", BodyState.CARRIED);
		}

		public void OnHandSecondary()
		{
			allowFollow = !allowFollow;
			RefreshFollowScreenIcon();
			onAllowFollowChanged?.Invoke(this);
		}

		public void PlayWoahLines()
		{
			PlayRandomVoiceLine(woahLines);
		}

		public void PlaySensualLines()
		{
			PlayRandomVoiceLine(sensualLines);
		}

		private void PlayRandomVoiceLine(AudioVoiceLine[] voiceLines)
		{
			if (voiceLines == null || voiceLines.Length == 0)
			{
				return;
			}
			int num = UnityEngine.Random.Range(0, voiceLines.Length);
			for (int i = 0; i < voiceLines.Length; i++)
			{
				AudioVoiceLine audioVoiceLine = voiceLines[(num + i) % voiceLines.Length];
				if (!(audioVoiceLine == null))
				{
					PlayLine(audioVoiceLine);
					break;
				}
			}
		}

		private void UpdateIdleTimer()
		{
			_idleTimer -= Time.deltaTime;
			if (!(_idleTimer > 0f))
			{
				ResetIdleTimer();
				TryPlayingIdleAnimation();
			}
		}

		private void ResetIdleTimer()
		{
			float num = Mathf.Max(0f, idleTimerMin);
			float maxInclusive = Mathf.Max(num, idleTimerMax);
			_idleTimer = UnityEngine.Random.Range(num, maxInclusive);
		}

		public void PlayAnimation(string animation, BodyState bodyState)
		{
			if (!(_animator == null) && !string.IsNullOrEmpty(animation))
			{
				_bodyState = bodyState;
				ResetIdleTimer();
				_animator.CrossFade(animation, 0.1f);
			}
		}

		private void TryPlayingIdleAnimation()
		{
			EnsureIdleAnimations();
			int bodyState = (int)_bodyState;
			if (bodyState < 0 || bodyState >= idleAnimations.Length)
			{
				return;
			}
			IdleAnimation[] animations = idleAnimations[bodyState].animations;
			if (animations == null || animations.Length == 0)
			{
				return;
			}
			IdleAnimation idleAnimation = null;
			int num = 0;
			foreach (IdleAnimation idleAnimation2 in animations)
			{
				if (idleAnimation2 != null && !string.IsNullOrEmpty(idleAnimation2.animation) && (!angry || idleAnimation2.allowIfAngry))
				{
					num++;
					if (UnityEngine.Random.Range(0, num) == 0)
					{
						idleAnimation = idleAnimation2;
					}
				}
			}
			if (idleAnimation != null)
			{
				PlayAnimation(idleAnimation.animation, _bodyState);
			}
		}

		private static BodyStateIdleAnimations[] CreateIdleAnimationSets()
		{
			BodyStateIdleAnimations[] array = new BodyStateIdleAnimations[Enum.GetValues(typeof(BodyState)).Length];
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = new BodyStateIdleAnimations();
			}
			return array;
		}

		private void EnsureIdleAnimations()
		{
			int length = Enum.GetValues(typeof(BodyState)).Length;
			if (idleAnimations == null)
			{
				idleAnimations = CreateIdleAnimationSets();
			}
			else if (idleAnimations.Length != length)
			{
				Array.Resize(ref idleAnimations, length);
			}
			for (int i = 0; i < idleAnimations.Length; i++)
			{
				if (idleAnimations[i] == null)
				{
					idleAnimations[i] = new BodyStateIdleAnimations();
				}
				if (idleAnimations[i].animations == null)
				{
					idleAnimations[i].animations = Array.Empty<IdleAnimation>();
				}
			}
		}
	}
}
