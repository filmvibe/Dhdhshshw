using System.Collections;
using UnityEngine;

namespace GAT
{
	[DisallowMultipleComponent]
	[RequireComponent(typeof(WolfMama))]
	public sealed class WolfMamaIdleBehaviors : MonoBehaviour
	{
		private const string CheerAnimation = "standing_cheer1";

		private const float WorkerLookDuration = 1f;

		[SerializeField]
		private AudioGroup clapAudioGroup;

		[SerializeField]
		private AudioGroup wowAudioGroup;

		[SerializeField]
		[Min(0f)]
		private float cheerInterval = 10f;

		[SerializeField]
		[Min(0f)]
		private float minCheerDistance = 6f;

		[SerializeField]
		[Min(0f)]
		private float workerLookRotationSpeed = 8f;

		private WolfMama _wolfMama;

		private float _nextCheerTime;

		private Coroutine _workerLookRotationCoroutine;

		private void Awake()
		{
			_wolfMama = GetComponent<WolfMama>();
		}

		private void OnEnable()
		{
			_nextCheerTime = 0f;
			GATPickupBehavior.onWorkersReachRigidTransformPickup += OnWorkersReachRigidTransformPickup;
		}

		private void OnDisable()
		{
			GATPickupBehavior.onWorkersReachRigidTransformPickup -= OnWorkersReachRigidTransformPickup;
			CancelIdleAnimation();
		}

		public void CancelIdleAnimation()
		{
			if (_workerLookRotationCoroutine != null)
			{
				StopCoroutine(_workerLookRotationCoroutine);
				_workerLookRotationCoroutine = null;
			}
			_wolfMama?.CancelTemporaryLook();
		}

		public void Clap()
		{
			World.soundManager?.PlayAudioGroup(base.transform.position, clapAudioGroup);
		}

		public void Wow()
		{
			World.soundManager?.PlayAudioGroup(base.transform.position, wowAudioGroup);
		}

		private void OnWorkersReachRigidTransformPickup(Handle[] workerHandles)
		{
			if (workerHandles == null || workerHandles.Length == 0 || _wolfMama == null || World.mapManager == null)
			{
				return;
			}
			float num = Mathf.Max(0f, minCheerDistance);
			float num2 = num * num;
			for (int i = 0; i < workerHandles.Length; i++)
			{
				Handle handle = workerHandles[i];
				if (!handle.isNull && World.mapManager.TryGetCachedPosition(handle, out var position) && (position - base.transform.position).sqrMagnitude <= num2)
				{
					_wolfMama.LookAtTemporary(handle);
					if (_workerLookRotationCoroutine != null)
					{
						StopCoroutine(_workerLookRotationCoroutine);
					}
					_workerLookRotationCoroutine = StartCoroutine(RotateTowardsWorker(handle));
					if (Time.time >= _nextCheerTime)
					{
						_wolfMama.PlayAnimation("standing_cheer1", BodyState.STANDING);
						_nextCheerTime = Time.time + Mathf.Max(0f, cheerInterval);
					}
					break;
				}
			}
		}

		private IEnumerator RotateTowardsWorker(Handle workerHandle)
		{
			float elapsed = 0f;
			while (base.isActiveAndEnabled && elapsed < 1f)
			{
				if (World.mapManager != null && World.mapManager.TryGetCachedPosition(workerHandle, out var position))
				{
					Vector3 targetForward = position - base.transform.position;
					targetForward.y = 0f;
					_wolfMama.LerpTransformForward(targetForward, workerLookRotationSpeed);
				}
				elapsed += Time.deltaTime;
				yield return null;
			}
			_workerLookRotationCoroutine = null;
		}
	}
}
