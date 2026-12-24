using System;
using System.Runtime.InteropServices;
using EyeMount.Formats.Mdl;

namespace EyeMount.Loaders;

/// <summary>A skinned studio vertex in the layout s&amp;box's standard shaders read.</summary>
[StructLayout( LayoutKind.Sequential )]
internal struct SkinnedVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.BlendIndices] public Color32 BlendIndices;
	[VertexLayout.BlendWeight] public Color32 BlendWeights;
}

/// <summary>
/// Converts a studio model (.mdl + .vvd + .vtx, optional .phy and .ani) into an s&amp;box model with its
/// skeleton, skins, body groups, attachments, collision, ragdoll bodies and sequences.
/// </summary>
internal sealed class ModelLoader : ResourceLoader<EyeGameMount>
{
	readonly string file;

	public ModelLoader( string file ) => this.file = file;

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			var model = Build();
			Host.Report.Time( "model", timer.Elapsed.TotalMilliseconds );
			if ( model is null ) return Host.Report.Fail( "model", file, "no geometry", Model.Error );
			Host.Report.Success( "model" );
			return model;
		}
		catch ( Exception e )
		{
			return Host.Report.Fail( "model", file, e.Message, Model.Error );
		}
	}

	string Sibling( string extension ) => file[..^4] + extension;

	Model Build()
	{
		var content = Host.Content;
		var mdlBytes = content.Read( file ) ?? throw new FileNotFoundException( file );
		var mdl = MdlFile.Read( mdlBytes );

		// Geometry is optional: animation libraries (npc_*_anim.mdl) have no body parts and often ship a stale .vvd.
		StudioVertex[] vertices = null;
		List<List<List<int[]>>> vtx = null;
		if ( mdl.BodyParts.Count > 0 )
		{
			var vvdBytes = content.Read( Sibling( ".vvd" ) ) ?? throw new FileNotFoundException( "missing .vvd" );
			vertices = VvdFile.Read( vvdBytes, mdl.Checksum );

			var vtxBytes = content.Read( Sibling( ".dx90.vtx" ) ) ?? content.Read( Sibling( ".vtx" ) ) ?? content.Read( Sibling( ".sw.vtx" ) )
				?? throw new FileNotFoundException( "missing .vtx" );
			vtx = VtxFile.Read( vtxBytes, mdl.Checksum );
		}
		vtx ??= new();

		var builder = Model.Builder.WithName( Path );
		var bind = mdl.BindPose();

		// Skeleton. When a model has meshes, the builder takes bone transforms in model space (they are the
		// skinning bind pose); a skeleton without meshes takes them relative to the parent bone.
		bool modelSpaceBones = vertices is not null;
		var boneNames = new string[mdl.Bones.Count];
		for ( int i = 0; i < mdl.Bones.Count; i++ )
		{
			var bone = mdl.Bones[i];
			boneNames[i] = UniqueName( bone.Name, boneNames, i );
			bool hasParent = bone.Parent >= 0 && bone.Parent < i;
			var parent = hasParent ? boneNames[bone.Parent] : null;
			var transform = modelSpaceBones || !hasParent ? bind[i] : new Transform( bone.Position, bone.Rotation );
			builder.AddBone( boneNames[i], transform.Position, transform.Rotation, parent );
		}

		// Materials and skins
		var familyMaterials = ResolveSkins( mdl );
		var defaultMaterials = familyMaterials[0];

		// Geometry: one mesh per studio mesh, grouped into body group choices.
		bool anyMesh = false;
		var bounds = new BBox();
		bool boundsSet = false;
		var usedMaterials = new List<int>();
		for ( int bp = 0; bp < mdl.BodyParts.Count && bp < vtx.Count; bp++ )
		{
			var part = mdl.BodyParts[bp];
			bool isGroup = part.Models.Count > 1;
			// Register every choice in order, empty ones included: the builder makes a group's first registered
			// choice its default, and Source's default is choice 0, which in E.Y.E.'s characters is "blank" (no
			// holstered guns, hats or glasses). The builder registers the choice before it drops the null mesh.
			if ( isGroup )
				for ( int m = 0; m < part.Models.Count; m++ ) builder.AddMesh( null, 0, part.Name, m );
			for ( int m = 0; m < part.Models.Count && m < vtx[bp].Count; m++ )
			{
				var subModel = part.Models[m];
				for ( int k = 0; k < subModel.Meshes.Count && k < vtx[bp][m].Count; k++ )
				{
					var studioMesh = subModel.Meshes[k];
					var indices = vtx[bp][m][k];
					if ( indices.Length < 3 ) continue;

					int first = subModel.VertexIndex + studioMesh.VertexOffset;
					var mesh = BuildMesh( vertices, first, studioMesh.VertexCount, indices, MaterialFor( defaultMaterials, studioMesh.Material ), out var meshBounds );
					if ( mesh is null ) continue;
					if ( !usedMaterials.Contains( studioMesh.Material ) ) usedMaterials.Add( studioMesh.Material );

					if ( isGroup ) builder.AddMesh( mesh, 0, part.Name, m );
					else builder.AddMesh( mesh );
					anyMesh = true;
					bounds = boundsSet ? bounds.AddBBox( meshBounds ) : meshBounds;
					boundsSet = true;
				}
			}
		}
		if ( !anyMesh && mdl.Animations.Count == 0 && mdl.IncludeModels.Count == 0 ) return null;
		if ( !anyMesh ) bounds = new BBox( -Vector3.One * 16, Vector3.One * 16 );

		// Skin families become material groups. Each group lists the materials in the order the meshes use them.
		if ( familyMaterials.Count > 1 )
		{
			for ( int f = 0; f < familyMaterials.Count; f++ )
			{
				var group = builder.AddMaterialGroup( f == 0 ? "default" : $"skin{f}" );
				foreach ( var material in usedMaterials ) group.AddMaterial( MaterialFor( familyMaterials[f], material ) );
			}
		}

		// Attachments
		foreach ( var attachment in mdl.Attachments )
		{
			var parent = attachment.Bone >= 0 && attachment.Bone < boneNames.Length ? boneNames[attachment.Bone] : null;
			builder.AddAttachment( attachment.Name, attachment.Position, attachment.Rotation, parent );
		}

		AddHitboxes( builder, mdl, boneNames );

		// Collision and ragdoll
		AddPhysics( builder, mdl, bind, boneNames );

		// Animation
		ModelAnimations.Add( Host, builder, file, mdl, boneNames );

		builder.WithViewBounds( mdl.View.Size.Length > 0.01f ? mdl.View : bounds );
		if ( mdl.Hull.Size.Length > 0.01f ) builder.WithHullBounds( mdl.Hull );
		if ( mdl.EyePosition != Vector3.Zero ) builder.WithEyePosition( mdl.EyePosition );
		return builder.Create();
	}

	/// <summary>
	/// The model's hitboxes, each a box on its bone, tagged with its hit group ("head", "chest", "stomach", "arm",
	/// "leg", "gear") so that a bullet's damage says where it landed, as Source's hit groups do.
	/// </summary>
	static void AddHitboxes( ModelBuilder builder, MdlFile mdl, string[] boneNames )
	{
		if ( mdl.Hitboxes.Count == 0 ) return;
		var set = builder.AddHitboxSet( "default" );
		for ( int i = 0; i < mdl.Hitboxes.Count; i++ )
		{
			var hitbox = mdl.Hitboxes[i];
			if ( (uint)hitbox.Bone >= (uint)boneNames.Length || hitbox.Bounds.Size.Length < 0.01f ) continue;
			var box = set.AddBox( string.IsNullOrWhiteSpace( hitbox.Name ) ? $"hitbox{i}" : hitbox.Name, boneNames[hitbox.Bone], hitbox.Bounds );
			foreach ( var tag in HitGroupTags( hitbox.Group ) ) box.AddTag( tag );
		}
	}

	/// <summary>Source's HITGROUP_ values as tags: left and right limbs share "arm" and "leg" and keep their side.</summary>
	internal static string[] HitGroupTags( int group ) => group switch
	{
		1 => ["head"],
		2 => ["chest"],
		3 => ["stomach"],
		4 => ["arm", "left"],
		5 => ["arm", "right"],
		6 => ["leg", "left"],
		7 => ["leg", "right"],
		10 => ["gear"],
		_ => [],
	};

	static string UniqueName( string name, string[] existing, int count )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) name = $"bone{count}";
		var candidate = name;
		int n = 1;
		while ( existing.Take( count ).Contains( candidate, StringComparer.OrdinalIgnoreCase ) ) candidate = $"{name}_{n++}";
		return candidate;
	}

	static Material MaterialFor( List<Material> family, int index ) =>
		index >= 0 && index < family.Count ? family[index] : family.FirstOrDefault() ?? Material.Load( "materials/dev/dev_measuregeneric01.vmat" );

	/// <summary>Materials for each skin family, indexed by skin reference (the mesh's material number).</summary>
	List<List<Material>> ResolveSkins( MdlFile mdl )
	{
		var byTexture = new Material[mdl.Textures.Count];
		for ( int t = 0; t < mdl.Textures.Count; t++ )
		{
			string found = null;
			foreach ( var candidate in mdl.MaterialCandidates( t ) )
			{
				if ( Host.Materials.MountMaterialPath( candidate ) is { } path ) { found = path; break; }
			}
			if ( found is null )
			{
				Host.Report.Missing( "material", $"{mdl.Textures[t]} (for {file})" );
				byTexture[t] = Material.Load( "materials/dev/dev_measuregeneric01.vmat" );
			}
			else byTexture[t] = Material.Load( found );
		}

		var families = new List<List<Material>>();
		if ( mdl.SkinFamilies.Count == 0 )
		{
			families.Add( byTexture.ToList() );
			return families;
		}
		foreach ( var family in mdl.SkinFamilies )
			families.Add( family.Select( t => t >= 0 && t < byTexture.Length ? byTexture[t] : byTexture.FirstOrDefault() ).ToList() );
		return families;
	}

	static Mesh BuildMesh( StudioVertex[] source, int first, int count, int[] indices, Material material, out BBox bounds )
	{
		bounds = default;
		if ( first < 0 || first + count > source.Length || count <= 0 ) return null;

		var verts = new SkinnedVertex[count];
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		for ( int i = 0; i < count; i++ )
		{
			var v = source[first + i];
			var weights = Weights( v );
			verts[i] = new SkinnedVertex
			{
				Position = v.Position,
				Normal = v.Normal,
				Tangent = v.Tangent,
				TexCoord = v.Uv,
				BlendIndices = new Color32( v.Bone0, v.BoneCount > 1 ? v.Bone1 : (byte)0, v.BoneCount > 2 ? v.Bone2 : (byte)0, 0 ),
				BlendWeights = weights,
			};
			min = Vector3.Min( min, v.Position );
			max = Vector3.Max( max, v.Position );
		}
		bounds = new BBox( min, max );

		// Source winds front faces clockwise; s&box expects the opposite.
		var tris = new int[indices.Length];
		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			tris[i] = indices[i];
			tris[i + 1] = indices[i + 2];
			tris[i + 2] = indices[i + 1];
		}
		for ( int i = 0; i < tris.Length; i++ )
			if ( tris[i] < 0 || tris[i] >= count ) return null;

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer<SkinnedVertex>( verts.Length, verts );
		mesh.CreateIndexBuffer( tris.Length, tris );
		mesh.Bounds = bounds;
		return mesh;
	}

	/// <summary>Bone weights as normalized bytes that sum to 255.</summary>
	static Color32 Weights( StudioVertex v )
	{
		int n = Math.Clamp( (int)v.BoneCount, 1, 3 );
		float w0 = n >= 1 ? v.Weight0 : 0, w1 = n >= 2 ? v.Weight1 : 0, w2 = n >= 3 ? v.Weight2 : 0;
		float sum = w0 + w1 + w2;
		if ( sum <= 0 ) { w0 = 1; sum = 1; }
		int b1 = (int)MathF.Round( w1 / sum * 255 );
		int b2 = (int)MathF.Round( w2 / sum * 255 );
		int b0 = Math.Max( 0, 255 - b1 - b2 );
		return new Color32( (byte)b0, (byte)b1, (byte)b2, 0 );
	}

	void AddPhysics( ModelBuilder builder, MdlFile mdl, Transform[] bind, string[] boneNames )
	{
		var bytes = Host.Content.Read( Sibling( ".phy" ) );
		if ( bytes is null ) return;
		PhyFile phy;
		try { phy = PhyFile.Read( bytes, mdl.Checksum ); }
		catch ( Exception e )
		{
			Host.Report.Fail<object>( "collision", Sibling( ".phy" ), e.Message, null );
			return;
		}
		if ( phy.Solids.Count == 0 ) return;

		int BoneIndex( string name )
		{
			if ( string.IsNullOrEmpty( name ) ) return 0;
			for ( int i = 0; i < mdl.Bones.Count; i++ )
				if ( mdl.Bones[i].Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) return i;
			return 0;
		}

		var surface = phy.Solids.Select( s => s.SurfaceProp ).FirstOrDefault( s => !string.IsNullOrEmpty( s ) ) ?? mdl.SurfaceProp;
		if ( !string.IsNullOrEmpty( surface ) && Surface.FindByName( surface ) is not null ) builder.WithSurface( surface );

		// A single solid is the model's collision. Its points are in the space of the bone it names.
		if ( phy.Solids.Count == 1 )
		{
			var solid = phy.Solids[0];
			var xf = bind.Length > 0 ? bind[BoneIndex( solid.BoneName )] : Transform.Zero;
			foreach ( var hull in solid.Hulls )
				builder.AddCollisionHull( hull.Points.Select( p => xf.PointToWorld( p ) ).ToList() );
			if ( mdl.Mass > 0 ) builder.WithMass( mdl.Mass );
			Host.Report.Success( "collision" );
			return;
		}

		// Several solids: a ragdoll, one body per bone, joined by the constraints.
		var bodyBones = new int[phy.Solids.Count];
		for ( int s = 0; s < phy.Solids.Count; s++ )
		{
			var solid = phy.Solids[s];
			int bone = BoneIndex( solid.BoneName );
			bodyBones[s] = bone;
			var body = builder.AddBody( solid.Mass, Surface.FindByName( solid.SurfaceProp ?? surface ), boneNames[bone] );
			body.SetBindPose( bind[bone] );
			foreach ( var hull in solid.Hulls )
			{
				var points = hull.Points.ToArray();
				// Hulls past 128 edges are rejected unsimplified, which left heads without a shape. The engine's
				// own importer simplifies those with IVR; do the same.
				PhysicsBodyBuilder.HullSimplify? simplify = 3 * points.Length - 6 > 128
					? new PhysicsBodyBuilder.HullSimplify { Method = PhysicsBodyBuilder.SimplifyMethod.IVR }
					: null;
				body.AddHull( points, null, simplify );
			}
		}

		foreach ( var c in phy.Constraints )
		{
			if ( c.Parent < 0 || c.Child < 0 || c.Parent >= bodyBones.Length || c.Child >= bodyBones.Length ) continue;
			var parentBind = bind[bodyBones[c.Parent]];
			var childBind = bind[bodyBones[c.Child]];
			// The joint sits at the child bone, expressed in each body's local space.
			var frame1 = parentBind.ToLocal( childBind );
			var joint = builder.AddBallJoint( c.Parent, c.Child, frame1, Transform.Zero, false );
			ModelAnimations.LimitJoint( joint, c );
		}

		// Bodies that no constraint joins still collide with each other. In a posed death (arms at the hips,
		// spine over the thighs) those hulls start overlapping and wedge the ragdoll upright, so the mount
		// lets ragdoll bodies pass through each other, as a ragdoll with "selfcollisions" "0" does.
		var joined = new HashSet<(int, int)>();
		foreach ( var c in phy.Constraints ) { joined.Add( (c.Parent, c.Child) ); joined.Add( (c.Child, c.Parent) ); }
		for ( int a = 0; a < bodyBones.Length; a++ )
			for ( int b = a + 1; b < bodyBones.Length; b++ )
				if ( !joined.Contains( (a, b) ) ) builder.AddCollisionExclusion( a, b );
		Host.Report.Success( "ragdoll" );
	}
}
