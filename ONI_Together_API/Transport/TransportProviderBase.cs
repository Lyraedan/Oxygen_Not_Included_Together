using System;
using System.Collections.Generic;
using JetBrains.Annotations;

namespace ONI_Together_API.Transport
{
    /// <summary>
    /// Convenience base class. Implementing members as public overrides keeps them
    /// discoverable by ONI Together's reflection bridge.
    /// </summary>
    [PublicAPI]
    public abstract class TransportProviderBase : ITransportProvider
    {
        public abstract string Id { get; }
        public abstract string DisplayName { get; }

        public virtual int ApiVersion => TransportAPI.CurrentApiVersion;

        public virtual TransportCapabilities Capabilities => TransportCapabilities.None;

        /// <summary>
        /// True when the transport needs a user login before it can host or join.
        /// Existing providers default to false.
        /// </summary>
        public virtual bool RequiresLogin => false;

        /// <summary>Current login state for providers that require a login.</summary>
        public virtual TransportLoginState LoginState => TransportLoginState.Ready;

        /// <summary>Human-readable login status shown in the Custom tab.</summary>
        public virtual string LoginMessage => string.Empty;

        /// <summary>Starts or retries the login flow. Safe to call repeatedly.</summary>
        public virtual void BeginLogin() { }

        /// <summary>
        /// Ends the current login session and forgets any saved credentials.
        /// Providers that support logout should override this.
        /// </summary>
        public virtual void EndLogin() { }

        /// <summary>True when this provider can list lobbies in the server browser.</summary>
        public virtual bool SupportsLobbyBrowser => false;

        /// <summary>True when this provider can apply Public/FriendsOnly/Private visibility.</summary>
        public virtual bool SupportsLobbyVisibility => false;

        /// <summary>Supplies host lobby metadata (name, visibility, password, size).</summary>
        public virtual void SetLobbyAdvertisement(TransportLobbyAdvertisement advertisement) { }

        /// <summary>Changes the visibility of the currently hosted lobby.</summary>
        public virtual void SetLobbyVisibility(TransportLobbyVisibility visibility) { }

        /// <summary>Starts or refreshes an asynchronous lobby search.</summary>
        public virtual void RefreshLobbyList() { }

        /// <summary>Returns the most recently received lobby list, or an empty array.</summary>
        public virtual TransportLobbyInfo[] GetLobbyList() => Array.Empty<TransportLobbyInfo>();

        public virtual TransportSetting[] GetSettings() => Array.Empty<TransportSetting>();

        /// <summary>
        /// Role-aware settings for providers that persist their own values. The
        /// default implementation returns <see cref="GetSettings()"/> unchanged.
        /// </summary>
        public virtual TransportSetting[] GetSettings(TransportSettingScope scope) => GetSettings();

        /// <summary>
        /// True when this provider stores its own settings and the main mod should
        /// use the provider's values instead of its fallback configuration.
        /// </summary>
        public virtual bool PersistsSettings => false;

        /// <summary>
        /// True when this provider already has saved values for the given role.
        /// Used once to migrate values from an older main-mod configuration.
        /// </summary>
        public virtual bool HasPersistedSettings(TransportSettingScope scope) => false;

        /// <summary>
        /// Called while the player edits settings in the Custom tab. Providers that
        /// persist their own values can save them here, before Start/Connect.
        /// </summary>
        public virtual void OnSettingsChanged(
            TransportSettingScope scope,
            Dictionary<string, string> settings)
        {
        }

        public abstract ITransportServer CreateServer();

        public abstract ITransportClient CreateClient();
    }
}
