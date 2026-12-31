using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using ONI_Together.Misc;
using UnityEngine;

namespace ONI_Together.Networking.OxySync
{
    /// <summary>
    /// A neutral read/write descriptor for a single SyncVar field, decoupled from
    /// <see cref="Shared.OxySync.NetworkBehaviour.SyncVarField"/> so the sync loop can
    /// handle both native behaviours and behaviours that live in the ONI Together API assembly.
    /// </summary>
    public struct SyncVarDescriptor
    {
        public string Name;
        public int Hash;
        public Type FieldType;
        public object LastSentValue;
        public Variant LastSentVariant;
        public float Epsilon;
        public int InterestGroup;
        public int SendMode;

        private FieldInfo _field;
        private Func<object, object> _getter;
        private Func<object, Variant> _variantGetter;
        private object _instance;

        private static readonly Dictionary<FieldInfo, Func<object, object>> _getterCache = new();
        private static readonly Dictionary<FieldInfo, Func<object, Variant>> _variantGetterCache = new();

        private static Func<object, object> GetOrCreateGetter(FieldInfo field)
        {
            if (field == null) return null;
            if (_getterCache.TryGetValue(field, out var getter))
                return getter;

            try
            {
                var param = System.Linq.Expressions.Expression.Parameter(typeof(object), "obj");
                var cast = System.Linq.Expressions.Expression.Convert(param, field.DeclaringType);
                var access = System.Linq.Expressions.Expression.Field(cast, field);
                var box = System.Linq.Expressions.Expression.Convert(access, typeof(object));
                getter = System.Linq.Expressions.Expression.Lambda<Func<object, object>>(box, param).Compile();
            }
            catch
            {
                getter = obj => field.GetValue(obj);
            }

            _getterCache[field] = getter;
            return getter;
        }

        private static Func<object, Variant> GetOrCreateVariantGetter(FieldInfo field)
        {
            if (field == null) return null;
            if (_variantGetterCache.TryGetValue(field, out var getter))
                return getter;

            // Only non-nullable value types: object-to-Variant treats null references as TypeCode.Null,
            // whereas the implicit Variant operators wrap a null reference as an empty value.
            if (!field.FieldType.IsValueType || System.Nullable.GetUnderlyingType(field.FieldType) != null)
            {
                _variantGetterCache[field] = null;
                return null;
            }

            try
            {
                var param = System.Linq.Expressions.Expression.Parameter(typeof(object), "obj");
                var cast = System.Linq.Expressions.Expression.Convert(param, field.DeclaringType);
                var access = System.Linq.Expressions.Expression.Field(cast, field);
                var body = System.Linq.Expressions.Expression.Convert(access, typeof(Variant));
                getter = System.Linq.Expressions.Expression.Lambda<Func<object, Variant>>(body, param).Compile();
            }
            catch
            {
                getter = null;
            }

            _variantGetterCache[field] = getter;
            return getter;
        }

        public static SyncVarDescriptor FromField(object instance, FieldInfo field, int hash,
            object lastSentValue, float epsilon, int interestGroup, int sendMode)
        {
            return new SyncVarDescriptor
            {
                Name = field.Name,
                Hash = hash,
                FieldType = field.FieldType,
                LastSentValue = lastSentValue,
                LastSentVariant = VariantHelper.ObjectToVariant(lastSentValue),
                Epsilon = epsilon,
                InterestGroup = interestGroup,
                SendMode = sendMode,
                _field = field,
                _getter = GetOrCreateGetter(field),
                _variantGetter = GetOrCreateVariantGetter(field),
                _instance = instance,
            };
        }

        public object GetValue() => _getter != null ? _getter(_instance) : _field?.GetValue(_instance);

        public Variant GetVariant() => _variantGetter != null
            ? _variantGetter(_instance)
            : VariantHelper.ObjectToVariant(GetValue());

        public void SetValue(object value)
        {
            if (_field != null)
                _field.SetValue(_instance, value);
            LastSentValue = value;
            LastSentVariant = VariantHelper.ObjectToVariant(value);
        }
    }

    /// <summary>
    /// A neutral descriptor for a Command / ClientRpc / TargetRpc method, decoupled from
    /// <c>Shared.OxySync.NetworkBehaviour.CachedMethod</c> so the debug tool can present and
    /// invoke both native and API-bridged behaviours.
    /// </summary>
    public struct RpcDescriptor
    {
        public string Name;
        public int Hash;
        public Type[] ArgTypes;
        public int InterestGroup;
    }

    /// <summary>
    /// Common surface implemented by native OxySync behaviours and by the API-bridge
    /// adapter, so <c>OxySyncManager</c> can drive a single list of behaviours.
    /// </summary>
    public interface ISyncBehaviour
    {
        int NetId { get; set; }
        int BehaviourId { get; set; }
        int InterestGroup { get; set; }

        float SyncInterval { get; }
        float LastSyncTime { get; set; }
        float LastActiveSyncTime { get; set; }

        GameObject GameObject { get; }
        bool IsDestroyed { get; }
        int GetMyWorldId();

        /// <summary>
        /// The actual behaviour Type (native or API), used for attribute-based lookups like
        /// <c>[FixedInterestGroup]</c> and world-group resolution.
        /// </summary>
        Type UnderlyingType { get; }

        /// <summary>
        /// The assembly the behaviour's OxySync copy lives in (the main mod for native
        /// behaviours, otherwise the consuming mod's API copy). Used for display only.
        /// </summary>
        System.Reflection.Assembly SourceAssembly { get; }

        int SyncVarCount { get; }
        SyncVarDescriptor GetSyncVar(int index);

        /// <summary>
        /// Refreshes cached SyncVar metadata (values, last-sent, etc). Native behaviours are
        /// already current and treat this as a no-op; the API bridge rebuilds its descriptors.
        /// Called at most once per behaviour per sync tick.
        /// </summary>
        void RefreshSyncVars();

        ulong GetAndClearDirtyBits();
        void MarkAllDirty();

        /// <summary>Flags a single SyncVar (by field hash) as dirty so it ships on the next tick.</summary>
        void MarkSyncVarDirty(int fieldHash);

        void SyncLastSentValues();

        /// <summary>Current (non-destructive) SyncVar dirty mask.</summary>
        ulong SyncVarDirtyBits { get; }

        void ApplySyncVar(int fieldHash, object value, long timestamp);

        /// <summary>Command methods declared on the behaviour (client -> host).</summary>
        IReadOnlyList<RpcDescriptor> Commands { get; }

        /// <summary>ClientRpc methods declared on the behaviour (host -> clients).</summary>
        IReadOnlyList<RpcDescriptor> ClientRpcs { get; }

        /// <summary>TargetRpc methods declared on the behaviour (host -> one client).</summary>
        IReadOnlyList<RpcDescriptor> TargetRpcs { get; }

        void InvokeCommand(int methodHash, byte[] args);
        void InvokeClientRpc(int methodHash, byte[] args);
        void InvokeTargetRpc(int methodHash, byte[] args);
    }
}
