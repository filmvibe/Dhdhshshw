using System;
using UnityEngine;

namespace GAT
{
	[RequireComponent(typeof(Animator))]
	public class Movie3D : MonoBehaviour
	{
		private static readonly int KeepGameCameraParameterID = Animator.StringToHash("keepGameCamera");

		[SerializeField]
		private Transform m_cameraOverride;

		private Animator m_animator;

		public Action onEnded;

		public Transform cameraOverride => m_cameraOverride;

		private void Awake()
		{
			m_animator = GetComponent<Animator>();
		}

		private void OnEnable()
		{
			if (!(Camera.main == null))
			{
				base.transform.position = Camera.main.transform.position + Vector3.down;
				base.transform.rotation = Tools.SafeLookRotation(Tools.FlatForward(Camera.main.transform.forward), Vector3.up);
			}
		}

		private void OnDisable()
		{
		}

		private void LateUpdate()
		{
			if (!(Camera.main == null) && !(cameraOverride == null))
			{
				float num = Mathf.Clamp01(m_animator.GetFloat(KeepGameCameraParameterID));
				float t = 1f - num;
				Camera.main.transform.position = Vector3.Lerp(Camera.main.transform.position, cameraOverride.position, t);
				Camera.main.transform.rotation = Quaternion.Slerp(Camera.main.transform.rotation, cameraOverride.rotation, t);
				World.playerController?.TeleportTo(Camera.main.transform.position, Camera.main.transform.forward);
			}
		}

		public void EndMovie()
		{
			onEnded?.Invoke();
		}
	}
}
