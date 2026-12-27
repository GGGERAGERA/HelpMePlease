using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
namespace Subject42.Combat.Telekinetic { public sealed partial class TelekineticRig {
        // Local bands inside the rig; authored gun groups retain their own internal ordering.
        private const int ChassisOrder=0, ModuleOrder=1, WeaponOrder=3;
        private readonly Dictionary<int,ParticleSystem[]> shotParticles=new();
        private readonly Dictionary<int,Color[]> authoredWeaponColors=new();
        private readonly Dictionary<int,Sprite[]> authoredWeaponSprites=new();
        private void PrepareWeaponEffects(TelekineticItem item,Subject42.Combat.OrbitalStation.OrbitalModuleView view)
        {
            if (item.Kind == TelekineticPart.Saw) return;
            var particles=view.Particles.Where(p=>p!=null).SelectMany(p=>p.GetComponentsInChildren<ParticleSystem>(true)).Distinct().ToArray();
            shotParticles[item.Id]=particles;
            // Both the core and its glow use the artist's six-frame sheet. Play one
            // synchronized burst per barrel, without moving the Relay contact bounds.
            var (width, length, lifetime) = item.Kind switch
            {
                TelekineticPart.Shotgun => (.46f, 1.4f, .15f),
                TelekineticPart.Sniper => (.7f, 2.6f, .12f),
                _ => (.8f, 1.05f, .105f)
            };
            var profile = Settings(item);
            Color tint = Color.Lerp(profile.Presentation?.Color ?? profile.Color, Color.white, .28f);
            foreach (var particle in particles)
            {
                particle.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                var main=particle.main; main.loop=false; main.playOnAwake=false;
                main.startLifetime = lifetime;
                main.startSizeX = width;
                main.startSizeY = length;
                main.startColor = tint;
                var emission = particle.emission;
                emission.rateOverTime = 0f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            }
        }
        private void FlashBladeEdge(Vector2 center, Vector2 normal, OrbitalWeaponSettings profile)
        {
            // Throw two short sparks along the spinning teeth, using the station's line pool.
            if (normal == Vector2.zero) normal = Vector2.up;
            var edge = center + normal * profile.ContactRadius;
            var tangent = Vector2.Perpendicular(normal) * Mathf.Sign(profile.SpinDegreesPerSecond);
            station.FlashLink(edge, edge + tangent * .42f + normal * .14f, Color.Lerp(profile.Color, Color.white, .45f), .12f);
            station.FlashLink(edge, edge + tangent * .17f + normal * .24f, Color.white, .08f, widthScale: 1.4f);
        }

        private void TriggerWeaponEffects(TelekineticItem item)
        {
            if (!shotParticles.TryGetValue(item.Id,out var particles)) return;
            foreach (var particle in particles) { particle.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear); particle.Play(false); }
        }
        private static void SetVisualGroup(Transform root,int layer,int order)
        {
            var group=root.GetComponent<SortingGroup>();
            if (group==null) group=root.gameObject.AddComponent<SortingGroup>();
            group.sortingLayerID=layer; group.sortingOrder=order; group.sortAtRoot=false;
        }
        private void ConfigureRigSorting()
        {
            if (Construction.GetComponent<SortingGroup>()!=null) return;
            var owner=station.Owner.Transform;
            var characterGroup=owner.GetComponentInParent<SortingGroup>();
            var visual=owner.GetComponent<CharacterMovement2D>()?.VisualRoot;
            var body=visual!=null ? visual.GetComponentsInChildren<SpriteRenderer>().FirstOrDefault(r=>r.enabled) : null;
            int layer=body!=null ? body.sortingLayerID : SortingLayer.NameToID("Default");
            int floor=body!=null ? body.sortingOrder : 0;
            foreach (var renderer in owner.GetComponentsInChildren<SpriteRenderer>())
                if (renderer.enabled && !renderer.transform.IsChildOf(station.transform) && renderer.sortingLayerID==layer &&
                    renderer.GetComponentInParent<SortingGroup>()==characterGroup)
                    floor=Mathf.Min(floor,renderer.sortingOrder);
            // The production rig shares the player's outer group. Compare on the body's INTERNAL
            // layer, below its shadow, rather than comparing Player-layer meshes with Default sprites.
            SetVisualGroup(Construction,layer,floor-1);
            SetVisualGroup(Construction.Cast<Transform>().First(t=>t.name=="Telekinetic chassis / visual only"),layer,ChassisOrder);
        }
        private void SyncViews()
        {
            // Rebuilding or relocating a blade isn't a swing through the intervening enemies.
            previousDiskPose = null;
            boardCacheValid = false;
            RebuildConnections();
            PruneDisconnectedLinks();
            ConfigureRigSorting();
            int visualLayer=Construction.GetComponent<SortingGroup>().sortingLayerID;
            var ids=new HashSet<int>(Build.Items.Select(c=>c.Id));
            foreach (var id in views.Keys.Where(id=>!ids.Contains(id)).ToArray())
            {
                views[id].SetActive(false);
                Destroy(views[id]);
                views.Remove(id);
                itemZones.Remove(id);
                weaponBodies.Remove(id);
                authoredWeaponColors.Remove(id);
                authoredWeaponSprites.Remove(id);
                shotParticles.Remove(id);
            }
            presentationRadius=CellSpacing*.65f;
            foreach (var c in Build.Items)
            {
                if (!views.TryGetValue(c.Id,out var go))
                {
                    go=new GameObject(TelekineticBuild.Label(c.Kind)+" #"+c.Id); go.transform.SetParent(Construction,false); views.Add(c.Id,go);
                    if (c.IsWeapon)
                    {
                        SetVisualGroup(go.transform,visualLayer,WeaponOrder);
                        var template=c.Kind==TelekineticPart.Pistol?PistolVisual:c.Kind==TelekineticPart.Shotgun?ShotgunVisual:c.Kind==TelekineticPart.Sniper?SniperVisual:SawVisual;
                        var art=Instantiate(template,go.transform); art.transform.localPosition=Vector3.zero; art.transform.localRotation=Quaternion.identity;
                        var authoredBody=art.GetComponent<Subject42.Combat.OrbitalStation.OrbitalModuleView>();
                        PrepareWeaponEffects(c,authoredBody); art.SetActive(true);
                        weaponBodies[c.Id]=authoredBody.Body.GetComponentsInChildren<SpriteRenderer>(true);
                        authoredWeaponColors[c.Id]=weaponBodies[c.Id].Select(renderer=>renderer.color).ToArray();
                        authoredWeaponSprites[c.Id]=weaponBodies[c.Id].Select(renderer=>renderer.sprite).ToArray();
                    }
                    else
                    {
                        var body=new GameObject("Pixel node").transform; body.SetParent(go.transform,false);
                        // Scale the renderer child; the cell transform remains in metres.
                        var node=body.gameObject.AddComponent<SpriteRenderer>(); ApplyIcon(node,c.Kind);
                        node.sortingLayerID=visualLayer; node.sortingOrder=ModuleOrder;
                        body.localScale=Vector3.one*.4f;
                    }
                }
                if (UsesWeaponQuality(c) && weaponBodies.TryGetValue(c.Id, out var gradedBodies) &&
                    authoredWeaponColors.TryGetValue(c.Id, out var colors))
                {
                    var originals = authoredWeaponSprites[c.Id];
                    for (int i = 0; i < gradedBodies.Length; i++)
                    {
                        var renderer = gradedBodies[i];
                        var variant = WeaponQualityArt.Get(originals[i], c.Level);
                        if (variant != renderer.sprite && variant != null)
                        {
                            renderer.sprite = variant;
                            var properties = new MaterialPropertyBlock();
                            renderer.GetPropertyBlock(properties);
                            properties.SetTexture("_MainTex", variant.texture);
                            renderer.SetPropertyBlock(properties);
                        }
                        renderer.color = variant == originals[i] ? Color.Lerp(colors[i], QualityColor(c.Level), .48f) : colors[i];
                    }
                    if (shotParticles.TryGetValue(c.Id, out var flashes) && c.Level > 1)
                        foreach (var particle in flashes)
                        {
                            var main = particle.main;
                            main.startColor = Color.Lerp(WeaponQualityArt.Energy(c.Level), Color.white, .22f);
                        }
                }
                go.transform.localPosition=c.Center*CellSpacing;
                go.transform.localRotation=Quaternion.Euler(0,0,c.IsWeapon ? ConstructorHeading(c) : 0);
                if (c.Kind==TelekineticPart.Saw) go.transform.localScale=Vector3.one*station.State.ContactSizeMultiplier;
                float reach=CellSpacing*.75f;
                if (weaponBodies.TryGetValue(c.Id,out var bodies))
                    foreach (var body in bodies)
                    {
                        Vector3 offset=body.transform.position-go.transform.position;
                        reach=Mathf.Max(reach,offset.magnitude+body.bounds.extents.magnitude);
                    }
                presentationRadius=Mathf.Max(presentationRadius,c.Center.magnitude*CellSpacing+reach);
            }
            StructureView.Rebuild();
        }

} }
