using System;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	/// <summary>
	/// Marks an OxySync behaviour whose traffic belongs to an OxyRecon domain so the
	/// packet tracker can attribute its syncvars and RPCs to OxyRecon.
	/// </summary>
	[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
	internal sealed class OxyReconSourceAttribute : Attribute
	{
		public string Domain { get; }

		public OxyReconSourceAttribute(string domain)
		{
			Domain = domain;
		}
	}
}
