using System;

namespace GAT
{
	public class RingBuffer<T>
	{
		private T[] buffer;

		private int head;

		private int tail;

		private int count;

		public int Capacity => buffer.Length;

		public int Count => count;

		public bool IsEmpty => count == 0;

		public bool IsFull => count == buffer.Length;

		public T this[int index]
		{
			get
			{
				if (index < 0 || index >= count)
				{
					throw new ArgumentOutOfRangeException();
				}
				return buffer[(head + index) % buffer.Length];
			}
		}

		public RingBuffer(int capacity)
		{
			if (capacity <= 0)
			{
				throw new ArgumentException("Capacity must be positive.");
			}
			buffer = new T[capacity];
			head = 0;
			tail = 0;
			count = 0;
		}

		public void AddToBack(T item)
		{
			if (IsFull)
			{
				throw new InvalidOperationException("RingBuffer is full");
			}
			buffer[tail] = item;
			tail = (tail + 1) % buffer.Length;
			count++;
		}

		public void AddToFront(T item)
		{
			if (IsFull)
			{
				throw new InvalidOperationException("RingBuffer is full");
			}
			head = (head - 1 + buffer.Length) % buffer.Length;
			buffer[head] = item;
			count++;
		}

		public T RemoveFromFront()
		{
			if (IsEmpty)
			{
				throw new InvalidOperationException("RingBuffer is empty");
			}
			T result = buffer[head];
			buffer[head] = default;
			head = (head + 1) % buffer.Length;
			count--;
			return result;
		}

		public T RemoveFromBack()
		{
			if (IsEmpty)
			{
				throw new InvalidOperationException("RingBuffer is empty");
			}
			tail = (tail - 1 + buffer.Length) % buffer.Length;
			T result = buffer[tail];
			buffer[tail] = default;
			count--;
			return result;
		}

		public T PeekFront()
		{
			if (IsEmpty)
			{
				throw new InvalidOperationException("RingBuffer is empty");
			}
			return buffer[head];
		}

		public T PeekBack()
		{
			if (IsEmpty)
			{
				throw new InvalidOperationException("RingBuffer is empty");
			}
			int num = (tail - 1 + buffer.Length) % buffer.Length;
			return buffer[num];
		}

		public void Clear()
		{
			if (count > 0)
			{
				Array.Clear(buffer, 0, buffer.Length);
			}
			head = 0;
			tail = 0;
			count = 0;
		}

		public T[] ToArray()
		{
			T[] array = new T[count];
			for (int i = 0; i < count; i++)
			{
				array[i] = buffer[(head + i) % buffer.Length];
			}
			return array;
		}
	}
}
