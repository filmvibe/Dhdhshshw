using System;
using UnityEngine;
using UnityEngine.InputSystem;
using family;

namespace GAT
{
	[DefaultExecutionOrder(1000)]
	public sealed class HeadpatTool : Tool
	{
		private sealed class SpringBone
		{
			public readonly Transform bone;

			public readonly bool hasDegreeRange;

			public readonly float degreeCenter;

			public readonly float degreeRange;

			public readonly float multiplier;

			public readonly bool eyeSide;

			public readonly string eyeBlinkBlendshape;

			public readonly SpringBoneSettings settings;

			public readonly bool applyPitch;

			public float sumDeltaDegrees;

			public float springVelocity;

			public float lastEyeBlinkTime = float.NegativeInfinity;

			public SpringBone(Transform bone, bool hasDegreeRange, float degreeCenter, float degreeRange, float multiplier, bool eyeSide, string eyeBlinkBlendshape, SpringBoneSettings settings, bool applyPitch)
			{
				this.bone = bone;
				this.hasDegreeRange = hasDegreeRange;
				this.degreeCenter = degreeCenter;
				this.degreeRange = degreeRange;
				this.multiplier = multiplier;
				this.eyeSide = eyeSide;
				this.eyeBlinkBlendshape = eyeBlinkBlendshape;
				this.settings = settings;
				this.applyPitch = applyPitch;
			}
		}

		private const string HeadpatModeParameter = "headpatMode";

		private static readonly int ActiveHeadpatSpeedParameter = Animator.StringToHash("patSpeed");

		private static readonly int ActiveChinpatParameter = Animator.StringToHash("activeChinpat");

		private static readonly Vector3[] SphereDirections = new Vector3[3]
		{
			Vector3.right,
			Vector3.up,
			Vector3.forward
		};

		[SerializeField]
		private Camera camera;

		[SerializeField]
		[Range(0f, 1f)]
		private float headpatContourScreenRatioSnap = 0.1f;

		[SerializeField]
		private float activeHeadpatDegMin = 10f;

		[SerializeField]
		private float activeHeadpatStateSpeed = 0.5f;

		[SerializeField]
		private float activeHeadpatDuration = 0.4f;

		[SerializeField]
		private float blinkHoldDuration = 0.5f;

		[SerializeField]
		private float minActiveHeadpadAnimationSpeed = 0.25f;

		[SerializeField]
		private float maxActiveHeadpadAnimationSpeed = 2.5f;

		[SerializeField]
		private float scratchMinPitch = 0.8f;

		[SerializeField]
		private float scratchMaxPitch = 1.2f;

		[SerializeField]
		private float scratchMaxVolume = 1f;

		[SerializeField]
		private float scratchVelMax = 180f;

		private PlayerController playerController;

		private HeadpatSetup activeSetup;

		private Animator activeAnimator;

		private FaceAnimations activeFaceAnimations;

		private bool isHeadpatting;

		private bool isContourLocked;

		private Vector3 lockedContourScreenPoint;

		private float previousHeadpatAngle;

		private bool hasPreviousHeadpatAngle;

		private float activeHeadpat;

		private float lastActiveHeadpatTime;

		private float activeChinpat;

		private float lastActiveChinpatTime;

		private float nextSoundTime;

		private SpringBone[] activeSpringBones;

		public bool IsHeadpatting => isHeadpatting;

		public HeadpatSetup ActiveSetup => activeSetup;

		private Camera ActiveCamera
		{
			get
			{
				object obj;
				if (!(camera != null))
				{
					obj = PlayerController.hand?.Camera;
					if (obj == null)
					{
						return Camera.main;
					}
				}
				else
				{
					obj = camera;
				}
				return (Camera)obj;
			}
		}

		public event Action<bool> onHeadpatModeChanged;

		private void Awake()
		{
			playerController = GetComponentInParent<PlayerController>();
		}

		public bool TryToggle()
		{
			if (isHeadpatting)
			{
				Stop();
				return true;
			}
			HandService hand = PlayerController.hand;
			if (hand == null || hand.ActiveCarryProxy == null)
			{
				return false;
			}
			HeadpatSetup component = hand.ActiveCarryProxy.GetComponent<HeadpatSetup>();
			if (component == null || component.headpatSphere == null)
			{
				return false;
			}
			component.enabled = true;
			activeSetup = component;
			activeAnimator = hand.ActiveCarryProxy;
			isHeadpatting = true;
			ResetHeadpatState(Time.time);
			if (activeSetup.scratchLoop != null)
			{
				activeSetup.scratchLoop.volume = 0f;
				activeSetup.scratchLoop.Play();
			}
			HeadpatSetup.EarBone[] earBones = component.earBones;
			int num = ((earBones != null) ? earBones.Length : 0);
			activeSpringBones = new SpringBone[num + 1];
			activeSpringBones[0] = new SpringBone(component.headBone, hasDegreeRange: false, 0f, 0f, 1f, eyeSide: false, null, component.HeadSettings, applyPitch: false);
			for (int i = 0; i < num; i++)
			{
				HeadpatSetup.EarBone earBone = component.earBones[i];
				activeSpringBones[i + 1] = new SpringBone(component.GetRuntimeEarBoneTransform(earBone), hasDegreeRange: true, earBone?.degreeCenter ?? 0f, earBone?.degreeRange ?? 0f, earBone?.multiplier ?? 1f, earBone?.eyeSide ?? false, earBone?.eyeBlinkBlendshape, component.EarSettings, applyPitch: true);
			}
			activeFaceAnimations = activeAnimator.GetComponentInChildren<FaceAnimations>(includeInactive: true);
			if ((object)playerController == null)
			{
				playerController = World.playerController;
			}
			playerController?.SetModalTool(this);
			hand.SetGrabLocked(locked: true);
			hand.SetHandCarryTransformUpdateWhileGrabLocked(update: true);
			hand.SetCrosshairAnchorSuppressed(suppressed: true);
			activeAnimator.SetBool("headpatMode", value: true);
			PlayerController.showCursor.Add(PlayerController.ReasonToShowCursor.HEADPAT);
			WarpCursorToSphere(component.headpatSphere);
			ReleaseCursor();
			ApplyDefaultCrosshair();
			onHeadpatModeChanged?.Invoke(obj: true);
			return true;
		}

		public override void UseToolPrimary(bool started)
		{
			if (!isHeadpatting)
			{
				return;
			}
			HeadpatSetup setup;
			Vector3 screenPoint;
			if (!started)
			{
				if (isContourLocked)
				{
					WarpCursorToScreenPoint(lockedContourScreenPoint);
				}
				isContourLocked = false;
				hasPreviousHeadpatAngle = false;
			}
			else if (TryGetActiveSetup(out setup) && TryGetHeadpatContourScreenPoint(setup.headpatSphere, out screenPoint) && IsContourWithinSnap(setup.headpatSphere, screenPoint))
			{
				isContourLocked = true;
				lockedContourScreenPoint = screenPoint;
				hasPreviousHeadpatAngle = TryGetHeadpatAngle(setup.headpatSphere, screenPoint, out previousHeadpatAngle);
				ApplyLockedCrosshair();
			}
		}

		private void LateUpdate()
		{
			if (!isHeadpatting)
			{
				return;
			}
			if (!TryGetActiveSetup(out var setup))
			{
				Stop();
				return;
			}
			ReleaseCursor();
			bool activelyHeadpatting = false;
			bool activelyChinpatting = false;
			Vector3 screenPoint2;
			if (isContourLocked)
			{
				if (TryGetHeadpatContourScreenPoint(setup.headpatSphere, out var screenPoint))
				{
					lockedContourScreenPoint = screenPoint;
					AccumulateHeadpatAngle(setup, screenPoint, out activelyHeadpatting, out activelyChinpatting);
				}
				ApplyLockedCrosshair();
			}
			else if (TryGetHeadpatContourScreenPoint(setup.headpatSphere, out screenPoint2) && IsContourWithinSnap(setup.headpatSphere, screenPoint2))
			{
				World.crosshair?.SetCrosshair(CrosshairStyle.GRAB_AVAILABLE);
				SetCrosshairAnchorScreenPoint(World.crosshair, GetMouseScreenPosition());
			}
			else
			{
				ApplyDefaultCrosshair();
			}
			UpdateActiveStates(activelyHeadpatting, activelyChinpatting);
			UpdateActivePatSounds();
			UpdateHeadpatEyeBlendshapes(setup);
			float num = maxActiveHeadpadAnimationSpeed - minActiveHeadpadAnimationSpeed;
			activeAnimator?.SetFloat(ActiveHeadpatSpeedParameter, minActiveHeadpadAnimationSpeed + activeHeadpat * num);
			activeAnimator?.SetFloat(ActiveChinpatParameter, activeChinpat);
			ApplyHeadpatMovement();
			UpdateScratchLoop();
		}

		public override void Stop()
		{
			if (isHeadpatting || !(activeSetup == null))
			{
				isHeadpatting = false;
				ResetHeadpatState(0f);
				ClearHeadpatEyeBlendshapes();
				activeSpringBones = null;
				if (activeSetup?.scratchLoop != null)
				{
					activeSetup.scratchLoop.volume = 0f;
					activeSetup.scratchLoop.Stop();
				}
				if (activeAnimator != null)
				{
					activeAnimator.SetBool("headpatMode", value: false);
				}
				playerController?.ClearModalTool(this);
				HandService hand = PlayerController.hand;
				hand?.SetHandCarryTransformUpdateWhileGrabLocked(update: false);
				hand?.SetGrabLocked(locked: false);
				hand?.SetCrosshairAnchorSuppressed(suppressed: false);
				PlayerController.showCursor.Remove(PlayerController.ReasonToShowCursor.HEADPAT);
				onHeadpatModeChanged?.Invoke(obj: false);
				activeSetup = null;
				activeAnimator = null;
				activeFaceAnimations = null;
				hand?.RefreshCrosshair();
				hand?.ResetCrosshairAnchor();
			}
		}

		private void UpdateScratchLoop()
		{
			AudioSource audioSource = activeSetup?.scratchLoop;
			if (!(audioSource == null))
			{
				float num = ((activeSpringBones != null && activeSpringBones.Length != 0) ? Mathf.Abs(activeSpringBones[0].springVelocity) : 0f);
				float t = ((scratchVelMax > 0f) ? Mathf.Clamp01(num / scratchVelMax) : 0f);
				audioSource.volume = Mathf.Lerp(0f, scratchMaxVolume, t);
				audioSource.pitch = Mathf.Lerp(scratchMinPitch, scratchMaxPitch, t);
			}
		}

		private void ResetHeadpatState(float nextSoundTime)
		{
			isContourLocked = false;
			lockedContourScreenPoint = default;
			previousHeadpatAngle = 0f;
			hasPreviousHeadpatAngle = false;
			activeHeadpat = 0f;
			lastActiveHeadpatTime = float.NegativeInfinity;
			activeChinpat = 0f;
			lastActiveChinpatTime = float.NegativeInfinity;
			this.nextSoundTime = nextSoundTime;
		}

		private void UpdateActivePatSounds()
		{
			if (!(activeSetup?.mouth == null) && !(Time.time < nextSoundTime))
			{
				bool num = activeHeadpat > 0.5f;
				bool flag = activeChinpat > 0.5f;
				if ((num || flag) && TryGetRandomSound((activeHeadpat >= activeChinpat) ? activeSetup.ActiveHeadpatSounds : activeSetup.ActiveChinpatSounds, out var sound))
				{
					activeSetup.mouth.PlayLine(sound);
					float num2 = Mathf.Max(0f, activeSetup.MinNextSoundInterval);
					float maxInclusive = Mathf.Max(num2, activeSetup.MaxNextSoundInterval);
					nextSoundTime = Time.time + UnityEngine.Random.Range(num2, maxInclusive);
				}
			}
		}

		private static bool TryGetRandomSound(AudioVoiceLine[] soundOptions, out AudioVoiceLine sound)
		{
			sound = null;
			if (soundOptions == null || soundOptions.Length == 0)
			{
				return false;
			}
			int num = UnityEngine.Random.Range(0, soundOptions.Length);
			for (int i = 0; i < soundOptions.Length; i++)
			{
				AudioVoiceLine audioVoiceLine = soundOptions[(num + i) % soundOptions.Length];
				if (!(audioVoiceLine == null) && !(audioVoiceLine.line == null))
				{
					sound = audioVoiceLine;
					return true;
				}
			}
			return false;
		}

		private void OnDisable()
		{
			Stop();
		}

		private bool TryGetActiveSetup(out HeadpatSetup setup)
		{
			setup = null;
			HandService hand = PlayerController.hand;
			if (hand == null || hand.ActiveCarryProxy == null)
			{
				return false;
			}
			setup = hand.ActiveCarryProxy.GetComponent<HeadpatSetup>();
			if (setup != null && setup.isActiveAndEnabled)
			{
				return setup.headpatSphere != null;
			}
			return false;
		}

		private bool IsContourWithinSnap(MeshRenderer headpatSphere, Vector3 contourScreenPoint)
		{
			Camera activeCamera = ActiveCamera;
			if (activeCamera == null || Mouse.current == null)
			{
				return false;
			}
			Vector2 a = Mouse.current.position.ReadValue();
			float sphereScreenRadius = GetSphereScreenRadius(activeCamera, headpatSphere);
			float num = sphereScreenRadius * Mathf.Max(0f, headpatContourScreenRatioSnap);
			if (sphereScreenRadius > 0f)
			{
				return Vector2.Distance(a, new Vector2(contourScreenPoint.x, contourScreenPoint.y)) <= num;
			}
			return false;
		}

		private void WarpCursorToSphere(MeshRenderer headpatSphere)
		{
			Camera activeCamera = ActiveCamera;
			Mouse current = Mouse.current;
			if (!(activeCamera == null) && current != null && !(headpatSphere == null))
			{
				Vector3 vector = activeCamera.WorldToScreenPoint(headpatSphere.transform.position);
				if (vector.z >= 0f)
				{
					current.WarpCursorPosition(new Vector2(vector.x, vector.y));
				}
			}
		}

		private static void WarpCursorToScreenPoint(Vector3 screenPoint)
		{
			Mouse.current?.WarpCursorPosition(new Vector2(screenPoint.x, screenPoint.y));
		}

		private static float GetSphereScreenRadius(Camera activeCamera, MeshRenderer headpatSphere)
		{
			if (activeCamera == null || headpatSphere == null)
			{
				return 0f;
			}
			Transform transform = headpatSphere.transform;
			Vector3 center = headpatSphere.localBounds.center;
			float sphereRadius = GetSphereRadius(headpatSphere);
			Vector3 vector = activeCamera.WorldToScreenPoint(transform.TransformPoint(center));
			if (vector.z < 0f || sphereRadius <= 1E-06f)
			{
				return 0f;
			}
			float num = 0f;
			for (int i = 0; i < SphereDirections.Length; i++)
			{
				Vector3 position = transform.TransformPoint(center + SphereDirections[i] * sphereRadius);
				Vector3 vector2 = activeCamera.WorldToScreenPoint(position);
				num = Mathf.Max(num, Vector2.Distance(vector, vector2));
			}
			return num;
		}

		private void ApplyDefaultCrosshair()
		{
			World.crosshair?.SetCrosshair(CrosshairStyle.DEFAULT);
			SetCrosshairAnchorScreenPoint(World.crosshair, GetMouseScreenPosition());
		}

		private void ApplyLockedCrosshair()
		{
			World.crosshair?.SetCrosshair(CrosshairStyle.HEADPAT);
			SetCrosshairAnchorScreenPoint(World.crosshair, lockedContourScreenPoint);
		}

		private void AccumulateHeadpatAngle(HeadpatSetup setup, Vector3 contourScreenPoint, out bool activelyHeadpatting, out bool activelyChinpatting)
		{
			activelyHeadpatting = false;
			activelyChinpatting = false;
			if (!TryGetHeadpatAngle(setup.headpatSphere, contourScreenPoint, out var angle))
			{
				return;
			}
			if (hasPreviousHeadpatAngle)
			{
				float num = 0f - Mathf.DeltaAngle(previousHeadpatAngle, angle);
				float deltaTime = Time.deltaTime;
				if (deltaTime <= 0f)
				{
					return;
				}
				bool flag = Mathf.Sin(angle * (MathF.PI / 180f)) >= 0f;
				bool flag2 = Mathf.Abs(num) > Mathf.Max(0f, activeHeadpatDegMin);
				activelyHeadpatting = flag & flag2;
				activelyChinpatting = !flag & flag2;
				for (int i = 0; i < activeSpringBones.Length; i++)
				{
					SpringBone springBone = activeSpringBones[i];
					if (!springBone.hasDegreeRange || IsAngleWithinRange(angle, springBone.degreeCenter, springBone.degreeRange))
					{
						springBone.springVelocity += num * springBone.settings.strength * springBone.multiplier / deltaTime;
					}
				}
			}
			previousHeadpatAngle = angle;
			hasPreviousHeadpatAngle = true;
		}

		private void UpdateActiveStates(bool activelyHeadpatting, bool activelyChinpatting)
		{
			float time = Time.time;
			float duration = Mathf.Max(0f, activeHeadpatDuration);
			float interpolation = Mathf.Clamp01(Time.deltaTime * Mathf.Max(0f, activeHeadpatStateSpeed));
			UpdateActiveState(activelyHeadpatting, ref activeHeadpat, ref lastActiveHeadpatTime, time, duration, interpolation);
			UpdateActiveState(activelyChinpatting, ref activeChinpat, ref lastActiveChinpatTime, time, duration, interpolation);
		}

		private static void UpdateActiveState(bool activelyPatting, ref float activeState, ref float lastActiveTime, float currentTime, float duration, float interpolation)
		{
			if (activelyPatting)
			{
				lastActiveTime = currentTime;
			}
			bool flag = currentTime - lastActiveTime <= duration;
			activeState = Mathf.Lerp(activeState, flag ? 1f : 0f, interpolation);
		}

		private void UpdateHeadpatEyeBlendshapes(HeadpatSetup setup)
		{
			if (activeFaceAnimations == null || activeSpringBones == null)
			{
				return;
			}
			float angle = 0f;
			bool flag = isContourLocked && TryGetHeadpatAngle(setup.headpatSphere, lockedContourScreenPoint, out angle);
			for (int i = 0; i < activeSpringBones.Length; i++)
			{
				SpringBone springBone = activeSpringBones[i];
				if (!string.IsNullOrEmpty(springBone.eyeBlinkBlendshape))
				{
					if (((activeHeadpat > 0.5f) & flag) && (!springBone.hasDegreeRange || IsAngleWithinRange(angle, springBone.degreeCenter, springBone.degreeRange)))
					{
						springBone.lastEyeBlinkTime = Time.time;
					}
					bool flag2 = Time.time - springBone.lastEyeBlinkTime <= Mathf.Max(0f, blinkHoldDuration);
					activeFaceAnimations.SetDefaultEyeBlendshape(springBone.eyeSide, flag2 ? springBone.eyeBlinkBlendshape : null);
				}
			}
		}

		private void ClearHeadpatEyeBlendshapes()
		{
			if (activeFaceAnimations == null || activeSpringBones == null)
			{
				return;
			}
			for (int i = 0; i < activeSpringBones.Length; i++)
			{
				SpringBone springBone = activeSpringBones[i];
				if (!string.IsNullOrEmpty(springBone.eyeBlinkBlendshape))
				{
					activeFaceAnimations.SetDefaultEyeBlendshape(springBone.eyeSide, null);
				}
			}
		}

		private static bool IsAngleWithinRange(float angle, float degreeCenter, float degreeRange)
		{
			degreeRange = Mathf.Abs(degreeRange);
			if (degreeRange >= 180f)
			{
				return true;
			}
			return Mathf.Abs(Mathf.DeltaAngle(degreeCenter, angle)) <= degreeRange;
		}

		private bool TryGetHeadpatAngle(MeshRenderer headpatSphere, Vector3 contourScreenPoint, out float angle)
		{
			angle = 0f;
			Camera activeCamera = ActiveCamera;
			if (activeCamera == null || headpatSphere == null)
			{
				return false;
			}
			Vector3 vector = activeCamera.WorldToScreenPoint(headpatSphere.transform.position);
			if (vector.z < 0f)
			{
				return false;
			}
			Vector2 vector2 = new Vector2(contourScreenPoint.x - vector.x, contourScreenPoint.y - vector.y);
			if (vector2.sqrMagnitude <= 1E-08f)
			{
				return false;
			}
			angle = Mathf.Atan2(vector2.y, vector2.x) * 57.29578f;
			return true;
		}

		private void ApplyHeadpatMovement()
		{
			if (activeSpringBones != null)
			{
				for (int i = 0; i < activeSpringBones.Length; i++)
				{
					SimulateHeadpatSpring(activeSpringBones[i], activeHeadpat, activeChinpat);
				}
			}
		}

		private static void SimulateHeadpatSpring(SpringBone springBone, float activeHeadpat, float activeChinpat)
		{
			float deltaTime = Time.deltaTime;
			float num = Mathf.Clamp01(springBone.settings.springiness) * 80f;
			springBone.springVelocity -= springBone.sumDeltaDegrees * num * deltaTime;
			springBone.springVelocity *= Mathf.Pow(Mathf.Clamp01(springBone.settings.decay), deltaTime * 60f);
			springBone.sumDeltaDegrees += springBone.springVelocity * deltaTime;
			float num2 = Mathf.Max(0f, springBone.settings.maxRoll);
			if (springBone.sumDeltaDegrees >= num2)
			{
				springBone.sumDeltaDegrees = num2;
				if (springBone.springVelocity > 0f)
				{
					springBone.springVelocity = 0f;
				}
			}
			else if (springBone.sumDeltaDegrees <= 0f - num2)
			{
				springBone.sumDeltaDegrees = 0f - num2;
				if (springBone.springVelocity < 0f)
				{
					springBone.springVelocity = 0f;
				}
			}
			if (!(springBone.bone == null))
			{
				float num3 = Mathf.Clamp(springBone.sumDeltaDegrees, 0f - num2, num2);
				float num4 = (springBone.applyPitch ? activeHeadpat : (activeHeadpat - activeChinpat)) * springBone.settings.activeHeadpatPitchForward * springBone.multiplier;
				Vector3 localEulerAngles = springBone.bone.localEulerAngles;
				if (springBone.applyPitch)
				{
					localEulerAngles.x += num3;
					localEulerAngles.z += num4;
				}
				else
				{
					localEulerAngles.z += num3;
					localEulerAngles.x += num4;
				}
				springBone.bone.localEulerAngles = localEulerAngles;
			}
		}

		private bool TryGetHeadpatContourScreenPoint(MeshRenderer headpatSphere, out Vector3 screenPoint)
		{
			screenPoint = default;
			Camera activeCamera = ActiveCamera;
			if (activeCamera == null || headpatSphere == null)
			{
				return false;
			}
			Vector2 vector = ((Mouse.current != null) ? Mouse.current.position.ReadValue() : new Vector2((float)Screen.width * 0.5f, (float)Screen.height * 0.5f));
			Ray worldRay = activeCamera.ScreenPointToRay(vector);
			if (!TryRaycastSphere(headpatSphere, worldRay, out var worldPoint) && !TryGetClosestSphereRayPoint(headpatSphere, worldRay, out worldPoint))
			{
				return false;
			}
			Transform transform = headpatSphere.transform;
			Bounds localBounds = headpatSphere.localBounds;
			Vector3 vector2 = transform.InverseTransformPoint(worldPoint);
			vector2 -= localBounds.center;
			vector2.z = 0f;
			float sphereRadius = GetSphereRadius(headpatSphere);
			if (sphereRadius <= 1E-06f)
			{
				return false;
			}
			Vector2 vector3 = new Vector2(vector2.x, vector2.y);
			if (vector3.sqrMagnitude <= 1E-08f)
			{
				vector3 = Vector2.up;
			}
			vector3.Normalize();
			Vector3 position = localBounds.center + new Vector3(vector3.x * sphereRadius, vector3.y * sphereRadius, 0f);
			Vector3 position2 = transform.TransformPoint(position);
			screenPoint = activeCamera.WorldToScreenPoint(position2);
			return screenPoint.z >= 0f;
		}

		private static bool TryRaycastSphere(MeshRenderer headpatSphere, Ray worldRay, out Vector3 worldPoint)
		{
			worldPoint = default;
			Transform transform = headpatSphere.transform;
			Matrix4x4 worldToLocalMatrix = transform.worldToLocalMatrix;
			Vector3 vector = worldToLocalMatrix.MultiplyPoint3x4(worldRay.origin);
			Vector3 vector2 = worldToLocalMatrix.MultiplyVector(worldRay.direction);
			float sqrMagnitude = vector2.sqrMagnitude;
			if (sqrMagnitude <= 1E-08f)
			{
				return false;
			}
			Bounds localBounds = headpatSphere.localBounds;
			vector -= localBounds.center;
			float sphereRadius = GetSphereRadius(headpatSphere);
			if (sphereRadius <= 1E-06f)
			{
				return false;
			}
			float num = 2f * Vector3.Dot(vector, vector2);
			float num2 = vector.sqrMagnitude - sphereRadius * sphereRadius;
			float num3 = num * num - 4f * sqrMagnitude * num2;
			if (num3 < 0f)
			{
				return false;
			}
			float num4 = Mathf.Sqrt(num3);
			float num5 = (0f - num - num4) / (2f * sqrMagnitude);
			float num6 = (0f - num + num4) / (2f * sqrMagnitude);
			float num7 = ((num5 >= 0f) ? num5 : num6);
			if (num7 < 0f)
			{
				return false;
			}
			Vector3 position = vector + vector2 * num7 + localBounds.center;
			worldPoint = transform.TransformPoint(position);
			return true;
		}

		private static bool TryGetClosestSphereRayPoint(MeshRenderer headpatSphere, Ray worldRay, out Vector3 worldPoint)
		{
			worldPoint = default;
			Transform transform = headpatSphere.transform;
			Matrix4x4 worldToLocalMatrix = transform.worldToLocalMatrix;
			Vector3 vector = worldToLocalMatrix.MultiplyPoint3x4(worldRay.origin);
			Vector3 vector2 = worldToLocalMatrix.MultiplyVector(worldRay.direction);
			float sqrMagnitude = vector2.sqrMagnitude;
			if (sqrMagnitude <= 1E-08f)
			{
				return false;
			}
			Bounds localBounds = headpatSphere.localBounds;
			vector -= localBounds.center;
			float num = Mathf.Max(0f, (0f - Vector3.Dot(vector, vector2)) / sqrMagnitude);
			Vector3 position = vector + vector2 * num + localBounds.center;
			worldPoint = transform.TransformPoint(position);
			return true;
		}

		private static float GetSphereRadius(MeshRenderer headpatSphere)
		{
			Bounds localBounds = headpatSphere.localBounds;
			return Mathf.Max(localBounds.extents.x, localBounds.extents.y, localBounds.extents.z);
		}

		private static void SetCrosshairAnchorScreenPoint(Crosshair crosshair, Vector3 screenPoint)
		{
			if (crosshair == null)
			{
				return;
			}
			Transform crosshairAnchor = crosshair.CrosshairAnchor;
			if (crosshairAnchor == null)
			{
				return;
			}
			RectTransform rectTransform = crosshairAnchor as RectTransform;
			RectTransform rectTransform2 = ((rectTransform != null) ? (rectTransform.parent as RectTransform) : null);
			if (rectTransform != null && rectTransform2 != null)
			{
				Canvas componentInParent = rectTransform.GetComponentInParent<Canvas>();
				Camera cam = ((componentInParent != null && componentInParent.renderMode != RenderMode.ScreenSpaceOverlay) ? componentInParent.worldCamera : null);
				if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform2, screenPoint, cam, out var localPoint))
				{
					rectTransform.anchoredPosition = localPoint;
					return;
				}
			}
			crosshairAnchor.localPosition = screenPoint - new Vector3((float)Screen.width * 0.5f, (float)Screen.height * 0.5f, 0f);
		}

		private static Vector3 GetMouseScreenPosition()
		{
			if (Mouse.current == null)
			{
				return new Vector3((float)Screen.width * 0.5f, (float)Screen.height * 0.5f, 0f);
			}
			return Mouse.current.position.ReadValue();
		}

		private static void ReleaseCursor()
		{
			Cursor.lockState = CursorLockMode.None;
			Cursor.visible = false;
		}
	}
}
