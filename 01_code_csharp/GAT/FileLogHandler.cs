using System;
using System.IO;
using UnityEngine;
using family;

namespace GAT
{
	public class FileLogHandler : ILogHandler
	{
		public static FileLogHandler main;

		private FileStream m_FileStream;

		private StreamWriter m_StreamWriter;

		public static ILogHandler m_DefaultLogHandler = Debug.unityLogger.logHandler;

		public static string logsFolder = Path.Combine(ItemManager.GameFolder(), "Logs");

		public string filename;

		public static void Initialize()
		{
			if (main != null)
			{
				return;
			}
			try
			{
				main = new FileLogHandler();
			}
			catch (Exception ex)
			{
				Debug.LogError("[FileLogHandler] Could not initialize file logging: " + ex);
			}
		}

		private FileLogHandler()
		{
			if (!Directory.Exists(logsFolder))
			{
				Directory.CreateDirectory(logsFolder);
			}
			filename = Path.Combine(logsFolder, DateTime.Now.ToString("MM-dd-yyyy-HH-mm-ss") + ".log");
			Reopen();
			Debug.unityLogger.logHandler = this;
			Debug.Log("[FileLogHandler] Logging into " + filename);
		}

		public void Close()
		{
			m_StreamWriter?.Flush();
			m_StreamWriter?.Close();
			m_FileStream?.Close();
			m_StreamWriter = null;
			m_FileStream = null;
		}

		public void Reopen()
		{
			m_FileStream = new FileStream(filename, FileMode.OpenOrCreate, FileAccess.ReadWrite);
			m_FileStream.Seek(m_FileStream.Length, SeekOrigin.Begin);
			m_StreamWriter = new StreamWriter(m_FileStream);
		}

		public void LogFormat(LogType logType, UnityEngine.Object context, string format, params object[] args)
		{
			LogString(logType, string.Format(format, args));
		}

		public void LogException(Exception exception, UnityEngine.Object context)
		{
			LogString(LogType.Exception, exception.ToString());
		}

		public void LogString(LogType logType, string str)
		{
			string text = "";
			switch (logType)
			{
			case LogType.Error:
				text = "[ERROR]";
				str = str + "\n" + Environment.StackTrace;
				break;
			case LogType.Exception:
				text = "[EXCEPTION]";
				str = str + "\n" + Environment.StackTrace;
				break;
			case LogType.Warning:
				text = "[WARNING]";
				break;
			case LogType.Log:
				text = "[LOG]";
				break;
			}
			if (m_StreamWriter != null)
			{
				long num = DateTimeOffset.Now.ToUnixTimeSeconds();
				m_StreamWriter.WriteLine(num + ":" + text + " " + str);
				m_StreamWriter.Flush();
			}
		}
	}
}
