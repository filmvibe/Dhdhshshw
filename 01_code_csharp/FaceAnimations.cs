using System;
using GAT;
using UnityEngine;

[DefaultExecutionOrder(1001)]
[RequireComponent(typeof(SkinnedMeshRenderer))]
public class FaceAnimations : MonoBehaviour
{
	[Header("Blink Settings")]
	[SerializeField]
	[Min(0.25f)]
	private float blinkTimerMin = 2.5f;

	[SerializeField]
	[Min(0.5f)]
	private float blinkTimerMax = 6f;

	[SerializeField]
	[Min(0.05f)]
	private float blinkDuration = 0.18f;

	[SerializeField]
	private string blinkBlendshape = "eyes_closed";

	[SerializeField]
	private string[] blinkFilterBlendshapes = Array.Empty<string>();

	[SerializeField]
	private string[] blinkOverrideBlendshapes = Array.Empty<string>();

	[SerializeField]
	private string[] quantizeBlendshapes = Array.Empty<string>();

	[SerializeField]
	private string defaultEyeBlendshape = string.Empty;

	[SerializeField]
	private string rightDefaultEyeBlendshape = string.Empty;

	[SerializeField]
	private string leftDefaultEyeBlendshape = string.Empty;

	[Header("Look At References")]
	[SerializeField]
	private Renderer eyeRenderer;

	[SerializeField]
	private Transform head;

	[SerializeField]
	private Animator animator;

	[Header("Eye Configuration")]
	[SerializeField]
	private Vector3 localEyeCenter = new Vector3(0.05f, 0f, 0f);

	[SerializeField]
	private int rightEyeMaterialIndex;

	[SerializeField]
	private int leftEyeMaterialIndex = 1;

	[Header("Look Settings")]
	[SerializeField]
	private bool allowHeadAndPupilLookAt;

	[SerializeField]
	private Transform lookTarget;

	[SerializeField]
	private Vector3 worldLookTarget;

	[SerializeField]
	private float lookOffsetMultiplier = 1f;

	[SerializeField]
	private float maxLookDegrees = 70f;

	[SerializeField]
	private float headLookLerpSpeed = 4f;

	[Range(0f, 1f)]
	[SerializeField]
	private float belowYMultiplier = 0.6f;

	private SkinnedMeshRenderer skinnedMeshRenderer;

	private int blinkIndex = -1;

	private int defaultEyeIndex = -1;

	private int rightDefaultEyeIndex = -1;

	private int leftDefaultEyeIndex = -1;

	private int[] blinkFilterIndices = Array.Empty<int>();

	private int[] blinkOverrideIndices = Array.Empty<int>();

	private int[] quantizeIndices = Array.Empty<int>();

	private bool blinkActive;

	private bool blinkControlledByAnimator;

	private float blinkTimer;

	private Material _rightEyeMaterialInstance;

	private Material _leftEyeMaterialInstance;

	private Texture _rightEyeDefaultPupilTexture;

	private Texture _leftEyeDefaultPupilTexture;

	private Quaternion defaultLocalHeadRotation;

	private Quaternion cachedLocalHeadRotation = Quaternion.identity;

	private Handle _activeGATHandle = Handle.Null;

	private float _gatLookEndTime;

	private Vector3 _cachedGATTargetPosition;

	private bool _hasCachedGATTargetPosition;

	private static readonly int noHeadLookParameterID = Animator.StringToHash("no_head_look");

	public bool temporaryGATTargetActive
	{
		get
		{
			if (allowHeadAndPupilLookAt && !_activeGATHandle.isNull)
			{
				return Time.unscaledTime < _gatLookEndTime;
			}
			return false;
		}
	}

	private void Awake()
	{
		skinnedMeshRenderer = GetComponent<SkinnedMeshRenderer>();
		EnsureEyeMaterialInstances();
		defaultLocalHeadRotation = (head ? head.localRotation : Quaternion.identity);
		cachedLocalHeadRotation = (head ? head.localRotation : Quaternion.identity);
	}

	private void OnEnable()
	{
		if (skinnedMeshRenderer == null)
		{
			skinnedMeshRenderer = GetComponent<SkinnedMeshRenderer>();
		}
		if (!(skinnedMeshRenderer == null) && !(skinnedMeshRenderer.sharedMesh == null))
		{
			blinkIndex = skinnedMeshRenderer.sharedMesh.GetBlendShapeIndex(blinkBlendshape);
			blinkFilterIndices = FindBlendshapeIndices(blinkFilterBlendshapes);
			blinkOverrideIndices = FindBlendshapeIndices(blinkOverrideBlendshapes);
			quantizeIndices = FindBlendshapeIndices(quantizeBlendshapes);
			defaultEyeIndex = FindBlendshapeIndex(defaultEyeBlendshape);
			rightDefaultEyeIndex = FindBlendshapeIndex(rightDefaultEyeBlendshape);
			leftDefaultEyeIndex = FindBlendshapeIndex(leftDefaultEyeBlendshape);
			blinkActive = false;
			blinkControlledByAnimator = false;
			blinkTimer = GetNextBlinkDelay();
			ApplyBlinkWeight();
		}
	}

	private void LateUpdate()
	{
		UpdateBlink();
		ApplyBlinkWeight();
		ApplyQuantizedBlendshapeWeights();
		if (allowHeadAndPupilLookAt)
		{
			UpdateGATTarget();
			if (TryGetLookTargetPosition(out var targetPosition))
			{
				UpdateHeadLook(targetPosition);
				UpdatePupilLook(targetPosition);
			}
		}
	}

	private void OnDisable()
	{
		blinkActive = false;
		blinkControlledByAnimator = false;
		blinkTimer = 0f;
		ApplyBlinkWeight();
	}

	private void UpdateBlink()
	{
		if (blinkIndex < 0)
		{
			return;
		}
		if (blinkActive)
		{
			blinkControlledByAnimator = false;
			if (!CanBlink())
			{
				blinkActive = false;
				blinkTimer = GetNextBlinkDelay();
				return;
			}
			blinkTimer -= Time.deltaTime;
			if (blinkTimer <= 0f)
			{
				blinkActive = false;
				blinkTimer = GetNextBlinkDelay();
			}
			return;
		}
		if (IsBlinkBlendshapeActive())
		{
			if (!blinkControlledByAnimator)
			{
				blinkTimer = GetNextBlinkDelay();
			}
			blinkControlledByAnimator = true;
			return;
		}
		blinkControlledByAnimator = false;
		blinkTimer -= Time.deltaTime;
		if (!(blinkTimer > 0f))
		{
			if (!CanBlink())
			{
				blinkTimer = GetNextBlinkDelay();
				return;
			}
			blinkActive = true;
			blinkTimer = Mathf.Max(0f, blinkDuration);
		}
	}

	private void ApplyBlinkWeight()
	{
		if (skinnedMeshRenderer == null)
		{
			return;
		}
		bool flag = IsBlinkFiltered();
		bool flag2 = defaultEyeIndex >= 0 || blinkActive || blinkControlledByAnimator;
		if (rightDefaultEyeIndex >= 0)
		{
			skinnedMeshRenderer.SetBlendShapeWeight(rightDefaultEyeIndex, flag2 ? 0f : 100f);
		}
		if (leftDefaultEyeIndex >= 0)
		{
			skinnedMeshRenderer.SetBlendShapeWeight(leftDefaultEyeIndex, flag2 ? 0f : 100f);
		}
		if (defaultEyeIndex >= 0)
		{
			skinnedMeshRenderer.SetBlendShapeWeight(defaultEyeIndex, (flag || blinkControlledByAnimator) ? 0f : 100f);
		}
		if (blinkIndex >= 0 && blinkIndex != defaultEyeIndex)
		{
			if (blinkActive)
			{
				skinnedMeshRenderer.SetBlendShapeWeight(blinkIndex, 100f);
			}
			else if (!blinkControlledByAnimator)
			{
				skinnedMeshRenderer.SetBlendShapeWeight(blinkIndex, 0f);
			}
		}
		if (blinkActive)
		{
			for (int i = 0; i < blinkOverrideIndices.Length; i++)
			{
				skinnedMeshRenderer.SetBlendShapeWeight(blinkOverrideIndices[i], 0f);
			}
		}
	}

	private void ApplyQuantizedBlendshapeWeights()
	{
		if (!(skinnedMeshRenderer == null))
		{
			for (int i = 0; i < quantizeIndices.Length; i++)
			{
				int index = quantizeIndices[i];
				float blendShapeWeight = skinnedMeshRenderer.GetBlendShapeWeight(index);
				skinnedMeshRenderer.SetBlendShapeWeight(index, (blendShapeWeight >= 50f) ? 100f : 0f);
			}
		}
	}

	private bool CanBlink()
	{
		if (skinnedMeshRenderer == null || blinkIndex < 0)
		{
			return false;
		}
		return !IsBlinkFiltered();
	}

	private bool IsBlinkBlendshapeActive()
	{
		if (skinnedMeshRenderer != null && blinkIndex >= 0)
		{
			return skinnedMeshRenderer.GetBlendShapeWeight(blinkIndex) > 0f;
		}
		return false;
	}

	private bool IsBlinkFiltered()
	{
		for (int i = 0; i < blinkFilterIndices.Length; i++)
		{
			if (skinnedMeshRenderer.GetBlendShapeWeight(blinkFilterIndices[i]) > 0f)
			{
				return true;
			}
		}
		return false;
	}

	private float GetNextBlinkDelay()
	{
		float num = Mathf.Max(0f, blinkTimerMin);
		float maxInclusive = Mathf.Max(num, blinkTimerMax);
		return UnityEngine.Random.Range(num, maxInclusive);
	}

	private int[] FindBlendshapeIndices(string[] blendshapeNames)
	{
		if (skinnedMeshRenderer == null || skinnedMeshRenderer.sharedMesh == null || blendshapeNames == null)
		{
			return Array.Empty<int>();
		}
		int[] array = new int[blendshapeNames.Length];
		int newSize = 0;
		foreach (string text in blendshapeNames)
		{
			if (!string.IsNullOrEmpty(text))
			{
				int blendShapeIndex = skinnedMeshRenderer.sharedMesh.GetBlendShapeIndex(text);
				if (blendShapeIndex >= 0)
				{
					array[newSize++] = blendShapeIndex;
				}
			}
		}
		Array.Resize(ref array, newSize);
		return array;
	}

	private int FindBlendshapeIndex(string blendshapeName)
	{
		if (skinnedMeshRenderer == null || skinnedMeshRenderer.sharedMesh == null || string.IsNullOrEmpty(blendshapeName))
		{
			return -1;
		}
		return skinnedMeshRenderer.sharedMesh.GetBlendShapeIndex(blendshapeName);
	}

	public void SetDefaultEyeBlendshape(string blendshapeName)
	{
		int num = defaultEyeIndex;
		defaultEyeBlendshape = blendshapeName ?? string.Empty;
		defaultEyeIndex = FindBlendshapeIndex(defaultEyeBlendshape);
		if (num >= 0 && num != defaultEyeIndex && skinnedMeshRenderer != null)
		{
			skinnedMeshRenderer.SetBlendShapeWeight(num, 0f);
		}
		ApplyBlinkWeight();
	}

	public void SetDefaultEyeBlendshape(bool eyeSide, string blendshapeName)
	{
		if (eyeSide)
		{
			int num = rightDefaultEyeIndex;
			rightDefaultEyeBlendshape = blendshapeName ?? string.Empty;
			rightDefaultEyeIndex = FindBlendshapeIndex(rightDefaultEyeBlendshape);
			if (num >= 0 && num != rightDefaultEyeIndex && skinnedMeshRenderer != null)
			{
				skinnedMeshRenderer.SetBlendShapeWeight(num, 0f);
			}
		}
		else
		{
			int num2 = leftDefaultEyeIndex;
			leftDefaultEyeBlendshape = blendshapeName ?? string.Empty;
			leftDefaultEyeIndex = FindBlendshapeIndex(leftDefaultEyeBlendshape);
			if (num2 >= 0 && num2 != leftDefaultEyeIndex && skinnedMeshRenderer != null)
			{
				skinnedMeshRenderer.SetBlendShapeWeight(num2, 0f);
			}
		}
		ApplyBlinkWeight();
	}

	public void TriggerBlink()
	{
		if (base.isActiveAndEnabled && blinkIndex >= 0 && (blinkActive || !IsBlinkBlendshapeActive()) && CanBlink())
		{
			blinkControlledByAnimator = false;
			blinkActive = true;
			blinkTimer = Mathf.Max(0f, blinkDuration);
		}
	}

	public void SetPupilTexture(Texture pupilTexture)
	{
		EnsureEyeMaterialInstances();
		Texture mainTexture = ((pupilTexture != null) ? pupilTexture : _rightEyeDefaultPupilTexture);
		Texture mainTexture2 = ((pupilTexture != null) ? pupilTexture : _leftEyeDefaultPupilTexture);
		if (_rightEyeMaterialInstance != null)
		{
			_rightEyeMaterialInstance.mainTexture = mainTexture;
		}
		if (_leftEyeMaterialInstance != null)
		{
			_leftEyeMaterialInstance.mainTexture = mainTexture2;
		}
	}

	public void SetTemporaryGATTarget(Handle handle, float duration)
	{
		if (!allowHeadAndPupilLookAt || handle.isNull)
		{
			RevokeGATTarget();
			return;
		}
		_activeGATHandle = handle;
		_gatLookEndTime = Time.unscaledTime + Mathf.Max(0f, duration);
		_hasCachedGATTargetPosition = false;
	}

	public void RevokeGATTarget()
	{
		_activeGATHandle = Handle.Null;
		_hasCachedGATTargetPosition = false;
	}

	private void EnsureEyeMaterialInstances()
	{
		if (!(eyeRenderer == null))
		{
			Material[] materials = eyeRenderer.materials;
			if (_rightEyeMaterialInstance == null && rightEyeMaterialIndex >= 0 && rightEyeMaterialIndex < materials.Length)
			{
				_rightEyeMaterialInstance = materials[rightEyeMaterialIndex];
				_rightEyeDefaultPupilTexture = _rightEyeMaterialInstance.GetTexture(Constants.baseMapID);
			}
			if (_leftEyeMaterialInstance == null && leftEyeMaterialIndex >= 0 && leftEyeMaterialIndex < materials.Length)
			{
				_leftEyeMaterialInstance = materials[leftEyeMaterialIndex];
				_leftEyeDefaultPupilTexture = _leftEyeMaterialInstance.GetTexture(Constants.baseMapID);
			}
		}
	}

	private void UpdateGATTarget()
	{
		if (!_activeGATHandle.isNull)
		{
			Vector3 position;
			if (Time.unscaledTime >= _gatLookEndTime)
			{
				RevokeGATTarget();
			}
			else if (World.mapManager != null && World.mapManager.TryGetCachedPosition(_activeGATHandle, out position))
			{
				_cachedGATTargetPosition = position;
				_hasCachedGATTargetPosition = true;
			}
		}
	}

	private bool TryGetLookTargetPosition(out Vector3 targetPosition)
	{
		if (!_activeGATHandle.isNull)
		{
			targetPosition = _cachedGATTargetPosition;
			return _hasCachedGATTargetPosition;
		}
		targetPosition = ((lookTarget != null) ? lookTarget.position : worldLookTarget);
		return true;
	}

	private void UpdateHeadLook(Vector3 targetPosition)
	{
		if ((bool)head && (bool)head.parent)
		{
			float num = ((animator != null) ? (1f - Mathf.Clamp01(animator.GetFloat(noHeadLookParameterID))) : 1f);
			head.localRotation = Quaternion.LerpUnclamped(head.localRotation, cachedLocalHeadRotation, num);
			Vector3 diff = targetPosition - head.position;
			if (diff.y < 0f)
			{
				diff.y *= belowYMultiplier;
			}
			Quaternion to = Tools.SafeLookRotation(diff, head.parent.up);
			to = Quaternion.RotateTowards(head.parent.rotation * defaultLocalHeadRotation, to, maxLookDegrees);
			head.rotation = Quaternion.LerpUnclamped(head.rotation, to, Time.deltaTime * headLookLerpSpeed * num);
			cachedLocalHeadRotation = head.localRotation;
		}
	}

	private void UpdatePupilLook(Vector3 targetPosition)
	{
		if (!(eyeRenderer == null) && !(head == null))
		{
			Vector3 vector = head.InverseTransformPoint(targetPosition);
			Vector3 normalized = (localEyeCenter - vector).normalized;
			Vector2 vector2 = new Vector2(normalized.x, normalized.y) * lookOffsetMultiplier;
			if (_rightEyeMaterialInstance != null)
			{
				_rightEyeMaterialInstance.SetVector(Constants.lookOffsetID, vector2);
			}
			Vector3 normalized2 = (new Vector3(0f - localEyeCenter.x, localEyeCenter.y, localEyeCenter.z) - vector).normalized;
			Vector2 vector3 = new Vector2(normalized2.x, normalized2.y) * lookOffsetMultiplier;
			if (_leftEyeMaterialInstance != null)
			{
				_leftEyeMaterialInstance.SetVector(Constants.lookOffsetID, vector3);
			}
		}
	}

	private void OnDrawGizmosSelected()
	{
		if (allowHeadAndPupilLookAt && !(head == null) && TryGetLookTargetPosition(out var targetPosition))
		{
			Gizmos.color = Color.magenta;
			Gizmos.DrawLine(head.TransformPoint(localEyeCenter), targetPosition);
			Vector3 position = new Vector3(0f - localEyeCenter.x, localEyeCenter.y, localEyeCenter.z);
			Gizmos.DrawLine(head.TransformPoint(position), targetPosition);
			Gizmos.DrawLine(head.position, targetPosition);
		}
	}
}
