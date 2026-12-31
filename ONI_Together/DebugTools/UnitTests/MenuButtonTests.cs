using System;
using System.Reflection;
using ONI_Together.Networking.OxySync;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MenuButtonTests
	{
		[UnitTest(name: "Menu buttons: callbacks of the game find their entry", category: "OxySync")]
		public static UnitTestResult CallbacksFindTheirEntry()
		{
			const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
			for (int i = 0; i < MenuButtons.All.Length; i++)
			{
				var owner = MenuButtons.All[i].Owner;
				if (Array.FindIndex(MenuButtons.All, button => button.Owner == owner) != i)
					return UnitTestResult.Fail($"{owner.Name} is listed twice");

				bool addsButtons = Array.Exists(owner.GetMethods(flags), method => method.Name == "OnRefreshUserMenu");
				foreach (var nested in owner.GetNestedTypes(flags))
				{
					foreach (var method in nested.GetMethods(flags))
					{
						addsButtons |= method.Name == "OnRefreshUserMenu";
						if (MenuButtons.IndexOf(method) != i)
							return UnitTestResult.Fail($"{nested.FullName}.{method.Name} doesn't lead to {owner.Name}");
					}
				}
				if (!addsButtons)
					return UnitTestResult.Fail($"{owner.Name} adds no button to the user menu");
			}
			if (MenuButtons.IndexOf(typeof(UserMenu).GetMethod(nameof(UserMenu.Refresh))) != -1)
				return UnitTestResult.Fail("A button that isn't listed was taken over");
			return UnitTestResult.Pass($"{MenuButtons.All.Length} buttons found");
		}
	}
}
