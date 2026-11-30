using System;
using System.Collections;
using UnityEngine;

namespace GAT
{
	public class GATResistGrabBehavior : MonoBehaviour
	{
		[SerializeField]
		private Template[] templates = Array.Empty<Template>();

		[SerializeField]
		[Min(0f)]
		private float resistDuration = 2f;

		[SerializeField]
		[Min(0f)]
		private float launchDuration = 2.5f;

		[SerializeField]
		[Min(0f)]
		private float bunchLength = 1.5f;

		[SerializeField]
		private AudioGroup grabAudioGroup;

		private GATTemplateRanges _cachedTemplateRanges;

		private Handle _resistingHandle = Handle.Null;

		private Handle[] _targetHandles = Array.Empty<Handle>();

		private GATBunch _resistBunch;

		private float _resistEndTime;

		private Vector3 _lastPlayerPosition;

		private Coroutine _launchCoroutine;

		private float _nextGrabAudioTime;

		public GATTemplateRanges TemplateRanges
		{
			get
			{
				if (_cachedTemplateRanges.entries == null)
				{
					if (!(World.gat != null))
					{
						return default;
					}
					return World.gat.GetTemplateRanges(templates);
				}
				return _cachedTemplateRanges;
			}
		}

		private bool IsResisting => !_resistingHandle.isNull;

		public bool IsInTemplate(Handle handle)
		{
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return false;
			}
			return TemplateRanges.IsWithinRange(World.gat.ResolveHandle(handle));
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.OnTemplateEntriesLayoutChanged += RefreshCachedRange;
				World.gat.onHandleDeleted += OnHandleDeleted;
			}
			HandService hand = PlayerController.hand;
			if (hand != null)
			{
				hand.onGATInstanceGrabbed += OnGATInstanceGrabbed;
				hand.onGATInstanceReleased += OnGATInstanceReleased;
			}
			RefreshCachedRange();
		}

		private void OnDisable()
		{
			if (World.gat != null)
			{
				World.gat.OnTemplateEntriesLayoutChanged -= RefreshCachedRange;
				World.gat.onHandleDeleted -= OnHandleDeleted;
			}
			HandService hand = PlayerController.hand;
			if (hand != null)
			{
				hand.onGATInstanceGrabbed -= OnGATInstanceGrabbed;
				hand.onGATInstanceReleased -= OnGATInstanceReleased;
			}
			if (_launchCoroutine != null)
			{
				StopCoroutine(_launchCoroutine);
				_launchCoroutine = null;
			}
			if (IsResisting)
			{
				Handle resistingHandle = _resistingHandle;
				_resistBunch?.Dispose();
				_resistBunch = null;
				_resistingHandle = Handle.Null;
				_targetHandles = Array.Empty<Handle>();
				hand?.SetGrabLocked(locked: false);
				if (hand != null && hand.IsHandCarryingGAT(resistingHandle))
				{
					hand.ReleaseCarriedGAT();
				}
			}
		}

		private void Update()
		{
			if (!IsResisting)
			{
				return;
			}
			HandService hand = PlayerController.hand;
			if (hand == null || !hand.IsHandCarryingGAT(_resistingHandle) || World.gat == null || !World.gat.IsHandleValid(_resistingHandle))
			{
				EndResistGrab(launch: false);
				return;
			}
			PlayerController playerController = World.playerController;
			if (playerController != null)
			{
				_lastPlayerPosition = playerController.CachedInstancePosition;
				World.gatUtilities?.SetInstancesMoveAwayFromPointImmediate(_targetHandles, _lastPlayerPosition);
			}
			if (!(Time.time < _resistEndTime) && !hand.ReleaseCarriedGAT())
			{
				EndResistGrab(launch: true);
			}
		}

		private void RefreshCachedRange()
		{
			_cachedTemplateRanges = ((World.gat != null) ? World.gat.GetTemplateRanges(templates) : default(GATTemplateRanges));
		}

		private void OnGATInstanceGrabbed(Handle handle)
		{
			if (IsResisting || !IsInTemplate(handle) || World.gat == null)
			{
				return;
			}
			PlayerController playerController = World.playerController;
			if (!(playerController == null) && playerController.IsPossessing && !playerController.PossessedHandle.isNull && World.gat.IsHandleValid(playerController.PossessedHandle))
			{
				if (grabAudioGroup != null && Time.time >= _nextGrabAudioTime)
				{
					World.soundManager?.PlayAudioGroup(playerController.CachedInstancePosition, grabAudioGroup);
					_nextGrabAudioTime = Time.time + 5f;
				}
				if (_launchCoroutine != null)
				{
					StopCoroutine(_launchCoroutine);
					_launchCoroutine = null;
				}
				_resistingHandle = handle;
				_targetHandles = new Handle[1] { handle };
				_lastPlayerPosition = playerController.CachedInstancePosition;
				_resistEndTime = Time.time + Mathf.Max(0f, resistDuration);
				if (World.gatBuncher != null)
				{
					_resistBunch = World.gatBuncher.CreateBunch();
					_resistBunch.AddPair(playerController.PossessedHandle, handle, Mathf.Max(0f, bunchLength));
				}
				HandService hand = PlayerController.hand;
				hand?.SetGrabLocked(locked: true);
				GATAnimationManager gatAnimationManager = World.gatAnimationManager;
				if ((object)gatAnimationManager != null)
				{
					Handle[] targetHandles = _targetHandles;
					int? motionSetFilterMatch = 0;
					Template templateFromHandle = World.gat.GetTemplateFromHandle(handle);
					gatAnimationManager.PlayAnimations(targetHandles, AnimationEnum.GRAB_RESIST, motionSetFilterMatch, filterOnlyWhenIdling: true, null, templateFromHandle);
				}
				if (resistDuration <= 0f && hand != null && !hand.ReleaseCarriedGAT())
				{
					EndResistGrab(launch: true);
				}
			}
		}

		private void OnGATInstanceReleased(Handle handle)
		{
			if (IsResisting && !(handle != _resistingHandle))
			{
				EndResistGrab(launch: true);
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (!IsResisting)
			{
				return;
			}
			if (!(handle == _resistingHandle))
			{
				Handle? obj = World.playerController?.PossessedHandle;
				if (!(handle == obj))
				{
					return;
				}
			}
			EndResistGrab(launch: false);
		}

		private void EndResistGrab(bool launch)
		{
			Handle resistingHandle = _resistingHandle;
			Vector3 point = ((World.playerController != null) ? World.playerController.CachedInstancePosition : _lastPlayerPosition);
			_resistBunch?.Dispose();
			_resistBunch = null;
			_resistingHandle = Handle.Null;
			_targetHandles = Array.Empty<Handle>();
			PlayerController.hand?.SetGrabLocked(locked: false);
			if (launch && !resistingHandle.isNull && launchDuration > 0f)
			{
				World.gatAnimationManager?.PlayAnimations(new Handle[1] { resistingHandle }, AnimationEnum.IDLE, 0, filterOnlyWhenIdling: false, AnimationEnum.GRAB_RESIST, World.gat?.GetTemplateFromHandle(resistingHandle));
				World.gatRunRandomlyBehavior?.Add(new Handle[1] { resistingHandle }, launchDuration);
				_launchCoroutine = StartCoroutine(LaunchAwayFromPoint(new Handle[1] { resistingHandle }, point));
			}
		}

		private IEnumerator LaunchAwayFromPoint(Handle[] handles, Vector3 point)
		{
			float endTime = Time.time + Mathf.Max(0f, launchDuration);
			while (Time.time < endTime)
			{
				World.gatUtilities?.SetInstancesMoveAwayFromPointImmediate(handles, point);
				yield return null;
			}
			_launchCoroutine = null;
		}
	}
}
