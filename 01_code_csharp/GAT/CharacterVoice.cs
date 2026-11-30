using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	[DefaultExecutionOrder(1000)]
	[DisallowMultipleComponent]
	[RequireComponent(typeof(AudioSource))]
	public sealed class CharacterVoice : MonoBehaviour
	{
		private const float FullBlendshapeWeight = 100f;

		[SerializeField]
		private AudioSource audioSource;

		[SerializeField]
		private SkinnedMeshRenderer smr;

		[SerializeField]
		private string defaultMouthBlendshape = string.Empty;

		[SerializeField]
		private List<string> defaultMouthFilterBlendshapes = new List<string>();

		[SerializeField]
		private List<PhonemeBlendshape> phonemeBlendshapes = new List<PhonemeBlendshape>();

		private Coroutine _lineCoroutine;

		private AudioVoiceLine _activeLine;

		private string _currentPhoneme = string.Empty;

		public AudioVoiceLine ActiveLine => _activeLine;

		public string CurrentPhoneme => _currentPhoneme;

		public event Action<CharacterVoice, string> onPhonemeChanged;

		private void Awake()
		{
			EnsureAudioSource();
			EnsurePhonemeBlendshapes();
		}

		private void OnValidate()
		{
			EnsurePhonemeBlendshapes();
		}

		private void OnDisable()
		{
			StopLine();
		}

		private void LateUpdate()
		{
			if (_activeLine != null && audioSource != null && audioSource.isPlaying)
			{
				SetCurrentPhoneme(_activeLine.GetPhonemeAtTime(audioSource.time));
				ApplyMouthBlendshape(_currentPhoneme);
			}
			else if (string.IsNullOrEmpty(_currentPhoneme))
			{
				ApplyDefaultMouthBlendshape();
			}
		}

		public void PlayLine(AudioVoiceLine line)
		{
			PlayLine(line, (line == null) ? 0f : line.volume);
		}

		public void SetDefaulMouthtBlendshape(string blendshapeName)
		{
			defaultMouthBlendshape = blendshapeName ?? string.Empty;
			if (_activeLine == null)
			{
				ApplyDefaultMouthBlendshape();
			}
		}

		public void PlayLine(AudioVoiceLine line, float volumeOverride)
		{
			StopLine();
			if (!(line == null) && !(line.line == null))
			{
				EnsureAudioSource();
				if (!(audioSource == null))
				{
					_activeLine = line;
					SetCurrentPhoneme(string.Empty);
					audioSource.clip = line.line;
					audioSource.volume = Mathf.Clamp01(volumeOverride);
					float num = Mathf.Max(0f, line.pitchRandom);
					audioSource.pitch = 1f + UnityEngine.Random.Range(0f - num, num);
					audioSource.loop = false;
					audioSource.Play();
					_lineCoroutine = StartCoroutine(PlayLineRoutine(line));
				}
			}
		}

		public void StopLine()
		{
			if (_lineCoroutine != null)
			{
				StopCoroutine(_lineCoroutine);
				_lineCoroutine = null;
			}
			if (_activeLine != null)
			{
				ApplyMouthBlendshape(defaultMouthBlendshape);
			}
			if (audioSource != null)
			{
				audioSource.Stop();
				audioSource.clip = null;
			}
			_activeLine = null;
			SetCurrentPhoneme(string.Empty);
		}

		public void PreviewLineAtTime(AudioVoiceLine line, float elapsedTime)
		{
			SetCurrentPhoneme((line == null) ? string.Empty : line.GetPhonemeAtTime(elapsedTime));
			ApplyMouthBlendshape(_currentPhoneme);
		}

		public void PreviewBlendshape(string blendshapeName)
		{
			ApplyBlendshape(blendshapeName);
		}

		private IEnumerator PlayLineRoutine(AudioVoiceLine line)
		{
			while (_activeLine == line && audioSource != null && audioSource.isPlaying)
			{
				yield return null;
			}
			if (!(_activeLine != line))
			{
				_lineCoroutine = null;
				ApplyDefaultMouthBlendshape();
				if (audioSource != null)
				{
					audioSource.Stop();
					audioSource.clip = null;
				}
				_activeLine = null;
				SetCurrentPhoneme(string.Empty);
			}
		}

		private void SetCurrentPhoneme(string phoneme)
		{
			if (phoneme == null)
			{
				phoneme = string.Empty;
			}
			if (!(_currentPhoneme == phoneme))
			{
				_currentPhoneme = phoneme;
				onPhonemeChanged?.Invoke(this, phoneme);
			}
		}

		private void ApplyMouthBlendshape(string phoneme)
		{
			string blendshapeName = FindBlendshapeName(phoneme);
			ApplyBlendshape(blendshapeName);
		}

		private void ApplyDefaultMouthBlendshape()
		{
			if (!IsDefaultMouthFiltered())
			{
				ApplyMouthBlendshape(defaultMouthBlendshape);
			}
		}

		private bool IsDefaultMouthFiltered()
		{
			if (smr == null || smr.sharedMesh == null)
			{
				return false;
			}
			for (int i = 0; i < defaultMouthFilterBlendshapes.Count; i++)
			{
				string text = defaultMouthFilterBlendshapes[i];
				if (!string.IsNullOrEmpty(text))
				{
					int blendShapeIndex = smr.sharedMesh.GetBlendShapeIndex(text);
					if (blendShapeIndex >= 0 && smr.GetBlendShapeWeight(blendShapeIndex) > 0f)
					{
						return true;
					}
				}
			}
			return false;
		}

		private void ApplyBlendshape(string blendshapeName)
		{
			EnsurePhonemeBlendshapes();
			if (smr == null || smr.sharedMesh == null)
			{
				return;
			}
			HashSet<int> hashSet = new HashSet<int>();
			for (int i = 0; i < phonemeBlendshapes.Count; i++)
			{
				PhonemeBlendshape phonemeBlendshape = phonemeBlendshapes[i];
				if (phonemeBlendshape != null)
				{
					AddBlendshapeIndex(hashSet, phonemeBlendshape.blendshape);
				}
			}
			foreach (int item in hashSet)
			{
				smr.SetBlendShapeWeight(item, 0f);
			}
			if (!string.IsNullOrEmpty(blendshapeName))
			{
				int blendShapeIndex = smr.sharedMesh.GetBlendShapeIndex(blendshapeName);
				if (blendShapeIndex >= 0)
				{
					smr.SetBlendShapeWeight(blendShapeIndex, 100f);
				}
			}
		}

		private string FindBlendshapeName(string character)
		{
			if (string.IsNullOrEmpty(character))
			{
				return string.Empty;
			}
			for (int i = 0; i < phonemeBlendshapes.Count; i++)
			{
				PhonemeBlendshape phonemeBlendshape = phonemeBlendshapes[i];
				if (phonemeBlendshape != null && phonemeBlendshape.character == character)
				{
					return phonemeBlendshape.blendshape;
				}
			}
			return string.Empty;
		}

		private void AddBlendshapeIndex(HashSet<int> indices, string blendshapeName)
		{
			if (!string.IsNullOrEmpty(blendshapeName) && !(smr == null) && !(smr.sharedMesh == null))
			{
				int blendShapeIndex = smr.sharedMesh.GetBlendShapeIndex(blendshapeName);
				if (blendShapeIndex >= 0)
				{
					indices.Add(blendShapeIndex);
				}
			}
		}

		private void EnsureAudioSource()
		{
			if (audioSource == null)
			{
				audioSource = GetComponent<AudioSource>();
			}
			if (audioSource != null)
			{
				audioSource.playOnAwake = false;
			}
		}

		private void EnsurePhonemeBlendshapes()
		{
			if (defaultMouthFilterBlendshapes == null)
			{
				defaultMouthFilterBlendshapes = new List<string>();
			}
			if (phonemeBlendshapes == null)
			{
				phonemeBlendshapes = new List<PhonemeBlendshape>();
			}
		}
	}
}
