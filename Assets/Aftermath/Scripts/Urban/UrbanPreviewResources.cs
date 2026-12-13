using UnityEngine;
namespace Aftermath.Prototype
{
    // Asset container for generated edit-mode meshes, materials, tiles and sprites.
    // Live gameplay creates and disposes its own resources and never edits this asset.
    // Generated meshes are large and disposable; no global serialization settings change.
    [PreferBinarySerialization]
    public sealed class UrbanPreviewResources : ScriptableObject { }
}
