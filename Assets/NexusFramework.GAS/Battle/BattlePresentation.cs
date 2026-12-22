using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace NexusFramework.GAS.ECS
{
    internal sealed class BattlePresentation : IGASEntityResolver
    {
        private readonly Dictionary<Entity, GameObject> _objects = new();
        private readonly Dictionary<GameObject, Entity> _entities = new();

        public GameObject GetGameObject(Entity entity)
        {
            if (!_objects.TryGetValue(entity, out var go)) return null;
            if (go != null) return go;
            UnbindGameObject(entity);
            return null;
        }

        public Entity GetEntity(GameObject go) => go != null && _entities.TryGetValue(go, out var entity) ? entity : Entity.Null;

        public void BindGameObject(Entity entity, GameObject go)
        {
            if (go == null || entity == Entity.Null) return;
            var reference = go.GetComponent<GASEntityRef>();
            if (reference != null && reference.Resolver != null &&
                (!ReferenceEquals(reference.Resolver, this) || reference.Entity != entity)) return;
            UnbindGameObject(entity);
            _objects.Add(entity, go);
            _entities.Add(go, entity);
            (reference != null ? reference : go.AddComponent<GASEntityRef>()).Initialize(entity, this);
        }

        public void UnbindGameObject(Entity entity)
        {
            if (!_objects.Remove(entity, out var go)) return;
            _entities.Remove(go);
            if (go != null) go.GetComponent<GASEntityRef>()?.MarkUnbound();
        }

        public bool IsEntityBound(Entity entity) => GetGameObject(entity) != null;
        public bool IsGameObjectBound(GameObject go) => GetEntity(go) != Entity.Null;

        internal void Clear()
        {
            foreach (var entity in new List<Entity>(_objects.Keys)) UnbindGameObject(entity);
        }
    }
}
