using System.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace GAT
{
	public class RigidWorldCanvas : MonoBehaviour
	{
		[SerializeField]
		private Canvas worldCanvas;

		[SerializeField]
		private RigidTransform rigidTransform;

		[SerializeField]
		[Min(0f)]
		private float showDistance = 6f;

		[SerializeField]
		private UnityEvent onGrabAttempted;

		private HandService subscribedHand;

		private Coroutine hoverCoroutine;

		private void Awake()
		{
			SetCanvasEnabled(enabled: false);
		}

		private void OnEnable()
		{
			Subscribe();
		}

		private void Start()
		{
			Subscribe();
			rigidTransform.SetFrozen(value: true);
		}

		private void OnDisable()
		{
			Unsubscribe();
			StopHoverCoroutine();
			SetCanvasEnabled(enabled: false);
		}

		private void Subscribe()
		{
			HandService hand = PlayerController.hand;
			if (!(hand == null) && !(subscribedHand == hand))
			{
				Unsubscribe();
				subscribedHand = hand;
				subscribedHand.onRigidHoverEnter += OnRigidHoverEnter;
				subscribedHand.onRigidHoverExit += OnRigidHoverExit;
				subscribedHand.onRigidGrabAttempted += OnRigidGrabAttempted;
			}
		}

		private void Unsubscribe()
		{
			if (!(subscribedHand == null))
			{
				subscribedHand.onRigidHoverEnter -= OnRigidHoverEnter;
				subscribedHand.onRigidHoverExit -= OnRigidHoverExit;
				subscribedHand.onRigidGrabAttempted -= OnRigidGrabAttempted;
				subscribedHand = null;
			}
		}

		private void OnRigidGrabAttempted(RigidTransform rigid)
		{
			if (!(rigid == null) && !(rigidTransform == null) && rigid.id == rigidTransform.id)
			{
				onGrabAttempted?.Invoke();
			}
		}

		private void OnRigidHoverEnter(RigidTransform rigid)
		{
			if (!(rigid == null) && !(rigidTransform == null) && rigid.id == rigidTransform.id)
			{
				StopHoverCoroutine();
				hoverCoroutine = StartCoroutine(UpdateCanvasWhileHovered(rigid.id));
			}
		}

		private void OnRigidHoverExit(RigidTransform rigid)
		{
			if (!(rigid == null) && !(rigidTransform == null) && rigid.id == rigidTransform.id)
			{
				StopHoverCoroutine();
				SetCanvasEnabled(enabled: false);
			}
		}

		private IEnumerator UpdateCanvasWhileHovered(int rigidId)
		{
			while (rigidTransform != null && rigidTransform.id == rigidId)
			{
				Camera main = Camera.main;
				bool flag = main != null && (main.transform.position - rigidTransform.position).sqrMagnitude <= showDistance * showDistance;
				SetCanvasEnabled(flag);
				if (flag && worldCanvas != null)
				{
					worldCanvas.transform.rotation = Tools.SafeLookRotation(worldCanvas.transform.position - main.transform.position, Vector3.up);
				}
				yield return null;
			}
			SetCanvasEnabled(enabled: false);
			hoverCoroutine = null;
		}

		private void StopHoverCoroutine()
		{
			if (hoverCoroutine != null)
			{
				StopCoroutine(hoverCoroutine);
				hoverCoroutine = null;
			}
		}

		private void SetCanvasEnabled(bool enabled)
		{
			if (worldCanvas != null)
			{
				worldCanvas.enabled = enabled;
			}
		}
	}
}
