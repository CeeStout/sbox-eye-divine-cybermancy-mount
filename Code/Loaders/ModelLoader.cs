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
		// Drawn without a sequence, a model should look the way the game draws it: in the first frame of its
		// default sequence (see MdlFile.DrawnPose). That pose becomes the bind pose, with the vertices skinned
		// into it. Animated, the model looks the same either way.
		var bind = mdl.BindPose();
		if ( vertices is not null && mdl.DrawnPose( AnimationBlocks( mdl ) ) is { } drawn )
		{
			vertices = Skinned( vertices, bind, drawn );
			bind = drawn;
		}

		// Skeleton. When a model has meshes, the builder takes bone transforms in model space (they are the
		// skinning bind pose); a skeleton without meshes takes them relative to the parent bone.
		bool modelSpaceBones = vertices is not null;
		var boneBounds = modelSpaceBones ? BoneBounds( vertices, bind ) : null;
		var boneNames = new string[mdl.Bones.Count];
		for ( int i = 0; i < mdl.Bones.Count; i++ )
		{
			var bone = mdl.Bones[i];
			boneNames[i] = UniqueName( bone.Name, boneNames, i );
			bool hasParent = bone.Parent >= 0 && bone.Parent < i;
			var parent = hasParent ? boneNames[bone.Parent] : null;
			var transform = modelSpaceBones || !hasParent ? bind[i] : new Transform( bone.Position, bone.Rotation );
			if ( boneBounds?[i] is { } box ) builder.AddBone( boneNames[i], transform.Position, transform.Rotation, box, parent );
			else builder.AddBone( boneNames[i], transform.Position, transform.Rotation, parent );
		}

		// Weapons from outside E.Y.E. hang on their holder's hold_R bone, as the citizen's; characters get one in their
		// right hand, so an NPC given another game's gun holds it instead of leaving it at its feet.
		int hand = file.StartsWith( "models/weapons/", StringComparison.OrdinalIgnoreCase ) ? -1
			: mdl.Bones.FindIndex( b => b.Parent >= 0 && b.Name.EndsWith( "Bip01_R_Hand", StringComparison.OrdinalIgnoreCase ) );
		Transform? hold = hand < 0 || boneNames.Contains( "hold_R" ) ? null : HandToHold;
		if ( hold is { } grip )
		{
			var transform = modelSpaceBones ? bind[hand].ToWorld( grip ) : grip;
			builder.AddBone( "hold_R", transform.Position, transform.Rotation, boneNames[hand] );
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
		AddPhysics( builder, mdl, bind, boneNames, anyMesh ? bounds : null );

		// Animation
		ModelAnimations.Add( Host, builder, file, mdl, boneNames, hold );

		builder.WithViewBounds( mdl.View.Size.Length > 0.01f ? mdl.View : bounds );
		if ( mdl.Hull.Size.Length > 0.01f ) builder.WithHullBounds( mdl.Hull );
		if ( mdl.EyePosition != Vector3.Zero ) builder.WithEyePosition( mdl.EyePosition );
		return builder.Create();
	}

	/// <summary>
	/// A citizen's hold_R in a Source biped's right hand: half a roll round, as E.Y.E.'s own guns show (see
	/// WeaponPrefabLoader.BipedHandToHold), and forward from the wrist into the palm (mount default).
	/// </summary>
	static readonly Transform HandToHold = new( new Vector3( 3.5f, 1f, 0 ), Rotation.From( 0, 0, 180 ) );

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

	byte[] AnimationBlocks( MdlFile mdl ) => AnimationBlocks( Host, file, mdl );

	static byte[] AnimationBlocks( EyeGameMount mount, string file, MdlFile mdl ) =>
		mdl.AnimBlocks.Count == 0 ? null : mount.Content.Read( mdl.AnimBlockName ?? file[..^4] + ".ani" ) ?? mount.Content.Read( file[..^4] + ".ani" );

	/// <summary>
	/// A model's drawn vertices in the first frame of <paramref name="sequence"/>, or of its default sequence when
	/// that's null (the pose it's drawn in, see <see cref="MdlFile.DrawnPose"/>); null when they can't be worked
	/// out. A prefab's spawn menu icon is framed on them: an NPC's idle can fold it well inside its bind pose's box,
	/// and a .vvd can hold vertices no triangle uses, which stretch the mesh bounds.
	/// </summary>
	internal static List<Vector3> DrawnPoints( EyeGameMount mount, string file, string sequence = null )
	{
		try
		{
			if ( mount.Content.Read( file ) is not { } bytes ) return null;
			var mdl = MdlFile.Read( bytes );
			if ( mdl.BodyParts.Count == 0 || mount.Content.Read( file[..^4] + ".vvd" ) is not { } vvd ) return null;
			if ( (mount.Content.Read( file[..^4] + ".dx90.vtx" ) ?? mount.Content.Read( file[..^4] + ".vtx" )) is not { } vtxBytes ) return null;
			var pose = sequence is null ? mdl.DrawnPose( AnimationBlocks( mount, file, mdl ) ) ?? mdl.BindPose() : ModelAnimations.FirstFrame( mount, file, mdl, sequence );
			if ( pose is null ) return null;
			var vertices = Skinned( VvdFile.Read( vvd, mdl.Checksum ), mdl.BindPose(), pose );
			var vtx = VtxFile.Read( vtxBytes, mdl.Checksum );

			// Only the vertices the triangles use: a .vvd can hold others that are never drawn.
			var used = new bool[vertices.Length];
			var points = new List<Vector3>();
			for ( int bp = 0; bp < mdl.BodyParts.Count && bp < vtx.Count; bp++ )
				for ( int m = 0; m < mdl.BodyParts[bp].Models.Count && m < vtx[bp].Count; m++ )
				{
					var subModel = mdl.BodyParts[bp].Models[m];
					for ( int k = 0; k < subModel.Meshes.Count && k < vtx[bp][m].Count; k++ )
					{
						int first = subModel.VertexIndex + subModel.Meshes[k].VertexOffset;
						foreach ( var index in vtx[bp][m][k] )
						{
							int i = first + index;
							if ( (uint)i >= (uint)vertices.Length || used[i] ) continue;
							used[i] = true;
							points.Add( vertices[i].Position );
						}
					}
				}
			return points.Count > 0 ? points : null;
		}
		catch ( Exception )
		{
			return null;
		}
	}

	/// <summary>
	/// Each bone's render bounds in its own space: the box around the vertices it moves. An animated model's bounds
	/// are the union of its bones' boxes, and a bone without one counts as a point, so without these a long gun's
	/// bounds were the few inches between its bones: the spawn menu framed it by its collision instead, and the
	/// renderer could cull it while its barrel was still in view.
	/// </summary>
	static BBox?[] BoneBounds( StudioVertex[] vertices, Transform[] bind )
	{
		var result = new BBox?[bind.Length];
		foreach ( var v in vertices )
		{
			int n = Math.Clamp( (int)v.BoneCount, 1, 3 );
			for ( int k = 0; k < n; k++ )
			{
				int bone = k == 0 ? v.Bone0 : k == 1 ? v.Bone1 : v.Bone2;
				float weight = n == 1 ? 1 : k == 0 ? v.Weight0 : k == 1 ? v.Weight1 : v.Weight2;
				if ( weight <= 0 || bone >= bind.Length ) continue;
				var local = bind[bone].PointToLocal( v.Position );
				result[bone] = result[bone] is { } box ? box.AddPoint( local ) : new BBox( local, local );
			}
		}
		return result;
	}

	/// <summary>Vertices skinned from the bind pose <paramref name="from"/> to the pose <paramref name="to"/>, by their bone weights.</summary>
	static StudioVertex[] Skinned( StudioVertex[] source, Transform[] from, Transform[] to )
	{
		var result = new StudioVertex[source.Length];
		for ( int i = 0; i < source.Length; i++ )
		{
			var v = source[i];
			int n = Math.Clamp( (int)v.BoneCount, 1, 3 );
			Vector3 position = default, normal = default, tangent = default;
			float total = 0;
			var tangent3 = new Vector3( v.Tangent.x, v.Tangent.y, v.Tangent.z );
			for ( int k = 0; k < n; k++ )
			{
				int bone = k == 0 ? v.Bone0 : k == 1 ? v.Bone1 : v.Bone2;
				float weight = n == 1 ? 1 : k == 0 ? v.Weight0 : k == 1 ? v.Weight1 : v.Weight2;
				if ( weight <= 0 || bone >= from.Length || bone >= to.Length ) continue;
				var local = from[bone];
				var posed = to[bone];
				position += posed.PointToWorld( local.PointToLocal( v.Position ) ) * weight;
				var turn = posed.Rotation * local.Rotation.Inverse;
				normal += turn * v.Normal * weight;
				tangent += turn * tangent3 * weight;
				total += weight;
			}
			if ( total > 0 )
			{
				v.Position = position / total;
				v.Normal = normal.Normal;
				tangent = tangent.Normal;
				v.Tangent = new Vector4( tangent.x, tangent.y, tangent.z, v.Tangent.w );
			}
			result[i] = v;
		}
		return result;
	}

	/// <summary>Share of a mesh's vertices whose normals face away from it above which none of its normals are trusted.</summary>
	const float BrokenNormals = 0.1f;

	/// <summary>
	/// Point normals that contradict the surface they're on the way it faces. A few models hold such normals, most
	/// of all the Depezador, where over half are well off. Source's lighting barely shows it, but to a physically
	/// based shader a surface seen from behind its normal reflects everything: the gun turned a flat pale grey.
	/// </summary>
	static void RepairNormals( SkinnedVertex[] verts, int[] indices )
	{
		var facing = new Vector3[verts.Length];
		var area = new float[verts.Length];
		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			int a = indices[i], b = indices[i + 1], c = indices[i + 2];
			if ( (uint)a >= (uint)verts.Length || (uint)b >= (uint)verts.Length || (uint)c >= (uint)verts.Length ) continue;
			// Source winds front faces clockwise.
			var cross = Vector3.Cross( verts[c].Position - verts[a].Position, verts[b].Position - verts[a].Position );
			float size = cross.Length;
			facing[a] += cross; facing[b] += cross; facing[c] += cross;
			area[a] += size; area[b] += size; area[c] += size;
		}
		// Vertices whose triangles face every way (both sides of a sheet) say nothing about their normals.
		bool Telling( int i ) => area[i] > 0 && facing[i].Length > area[i] * 0.3f;
		int used = 0, away = 0;
		for ( int i = 0; i < verts.Length; i++ )
		{
			if ( !Telling( i ) ) continue;
			used++;
			if ( Vector3.Dot( facing[i].Normal, verts[i].Normal ) < -0.2f ) away++;
		}
		if ( away == 0 ) return;
		float least = away > used * BrokenNormals ? 0.7f : -0.2f;
		for ( int i = 0; i < verts.Length; i++ )
		{
			if ( !Telling( i ) ) continue;
			var normal = facing[i].Normal;
			if ( Vector3.Dot( normal, verts[i].Normal ) >= least ) continue;
			verts[i].Normal = normal;
			var tangent = new Vector3( verts[i].Tangent.x, verts[i].Tangent.y, verts[i].Tangent.z );
			tangent -= normal * Vector3.Dot( tangent, normal );
			if ( tangent.Length < 0.01f ) tangent = Vector3.Cross( normal, MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward );
			tangent = tangent.Normal;
			verts[i].Tangent = new Vector4( tangent.x, tangent.y, tangent.z, verts[i].Tangent.w );
		}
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
		}
		RepairNormals( verts, indices );
		// Bounds of the vertices the triangles use: a mesh's vertex range can hold vertices no triangle draws
		// (scrab.mdl has some 20 units below its body), which pushed the spawn menu icon off-centre.
		foreach ( var index in indices )
		{
			if ( (uint)index >= (uint)count ) continue;
			min = Vector3.Min( min, verts[index].Position );
			max = Vector3.Max( max, verts[index].Position );
		}
		if ( min.x > max.x ) return null;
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

	/// <summary>
	/// A single collision solid's hulls in model space. studiomdl writes a single solid in model space as the
	/// game draws the model (see <see cref="MdlFile.DrawnPose"/>), not in the space of the bone it names,
	/// for all but a few models; those few are in their bone's space. Both readings are tried and the one that
	/// fits the mesh is kept. Before this, a solid naming no bone took the root bone's bind pose, which put the
	/// collision of 133 models (every weapon lying in the world among them) a quarter turn off.
	/// </summary>
	static List<List<Vector3>> PlaceSolid( PhySolid solid, MdlFile mdl, Transform[] bind, BBox? meshBounds )
	{
		var points = solid.Hulls.Select( h => h.Points ).ToList();
		if ( bind.Length == 0 ) return points.Select( h => h.ToList() ).ToList();
		int bone = 0;
		for ( int i = 0; i < mdl.Bones.Count; i++ )
			if ( mdl.Bones[i].Name.Equals( solid.BoneName, StringComparison.OrdinalIgnoreCase ) ) { bone = i; break; }

		var readings = new List<Func<Vector3, Vector3>> { p => p, p => bind[bone].PointToWorld( p ) };
		if ( meshBounds is { } mesh )
			readings = readings.OrderBy( place => Misfit( BBox.FromPoints( points.SelectMany( h => h ).Select( place ) ), mesh ) ).ToList();
		var best = readings[0];
		return points.Select( h => h.Select( best ).ToList() ).ToList();

		static float Misfit( BBox shape, BBox mesh ) => (shape.Mins - mesh.Mins).Abs().Length + (shape.Maxs - mesh.Maxs).Abs().Length;
	}

	/// <summary>
	/// Whether collision from a .phy whose checksum is stale still fits the model, scaling it into place when it
	/// was built before the model was rescaled. E.Y.E.'s signs (models/pubs/pancarte_*) were recompiled after
	/// their collision with the same shape, so they fit as they are; crushed_wall_01_decal's collision is a
	/// uniform 4/3 of the model and is scaled down. A shape that fits neither way is refused. The model's
	/// box is its mesh's bounds when it has meshes (w_deusmiss's header hull is turned a quarter round).
	/// </summary>
	static bool FitStaleCollision( List<List<Vector3>> hulls, BBox model )
	{
		var points = hulls.SelectMany( h => h ).ToList();
		if ( points.Count == 0 || model.Size.Length <= 0 ) return false;
		var shape = BBox.FromPoints( points );
		float slack = Math.Max( 4, model.Size.Length * 0.03f );
		if ( Contains( model, shape, slack ) ) return true;

		// The same shape at another scale: every axis off by one factor, centred on the model.
		var ratio = new Vector3( Ratio( model.Size.x, shape.Size.x ), Ratio( model.Size.y, shape.Size.y ), Ratio( model.Size.z, shape.Size.z ) );
		var factors = new[] { ratio.x, ratio.y, ratio.z }.Where( f => f > 0 ).ToList();
		if ( factors.Count < 2 ) return false;
		float scale = factors.Average();
		if ( factors.Any( f => Math.Abs( f - scale ) > scale * 0.03f ) || Math.Abs( scale - 1 ) < 0.03f ) return false;
		var scaled = BBox.FromPoints( points.Select( p => p * scale ) );
		if ( !Contains( model, scaled, slack ) ) return false;
		foreach ( var hull in hulls )
			for ( int i = 0; i < hull.Count; i++ ) hull[i] *= scale;
		return true;

		// Axes thinner than a few units (a sign's face) say nothing about scale.
		static float Ratio( float model, float shape ) => model > 8 && shape > 8 ? model / shape : 0;
		static bool Contains( BBox outer, BBox inner, float slack ) =>
			inner.Mins.x >= outer.Mins.x - slack && inner.Mins.y >= outer.Mins.y - slack && inner.Mins.z >= outer.Mins.z - slack &&
			inner.Maxs.x <= outer.Maxs.x + slack && inner.Maxs.y <= outer.Maxs.y + slack && inner.Maxs.z <= outer.Maxs.z + slack;
	}

	/// <summary>Whether a hull has more than the 128 edges the physics takes unsimplified (a closed hull of n points has up to 3n - 6).</summary>
	static bool TooBig( List<Vector3> points ) => 3 * points.Count - 6 > 128;

	void AddPhysics( ModelBuilder builder, MdlFile mdl, Transform[] bind, string[] boneNames, BBox? meshBounds )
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

		// A single solid is the model's collision, placed to fit the mesh as it's drawn without a sequence.
		if ( phy.Solids.Count == 1 )
		{
			var solid = phy.Solids[0];
			var hulls = PlaceSolid( solid, mdl, bind, meshBounds );
			if ( !phy.ChecksumMatches && !FitStaleCollision( hulls, meshBounds ?? mdl.Hull ) )
			{
				Host.Report.Fail<object>( "collision", Sibling( ".phy" ), "PHY checksum doesn't match the MDL and its shape doesn't fit the model", null );
				return;
			}
			// The model's plain collision hulls go to the physics unsimplified, and one past 128 edges is dropped
			// (carno_head, haker and the rest had no collision at all). Such a model gets a single body instead,
			// whose hulls the engine's importer simplifies the way it does for its own models.
			if ( hulls.Any( TooBig ) )
			{
				var body = builder.AddBody( mdl.Mass > 0 ? mdl.Mass : solid.Mass, Surface.FindByName( solid.SurfaceProp ?? surface ) );
				foreach ( var hull in hulls )
					body.AddHull( CollectionsMarshal.AsSpan( hull ), null, TooBig( hull ) ? new PhysicsBodyBuilder.HullSimplify { Method = PhysicsBodyBuilder.SimplifyMethod.IVR } : null );
			}
			else
			{
				foreach ( var hull in hulls )
					builder.AddCollisionHull( hull );
				if ( mdl.Mass > 0 ) builder.WithMass( mdl.Mass );
			}
			Host.Report.Success( "collision" );
			return;
		}

		// Several solids: a ragdoll, one body per bone, joined by the constraints. A stale ragdoll can't be
		// checked against the model the way one solid can, so it's left out.
		if ( !phy.ChecksumMatches )
		{
			Host.Report.Fail<object>( "collision", Sibling( ".phy" ), "PHY checksum doesn't match the MDL", null );
			return;
		}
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
				PhysicsBodyBuilder.HullSimplify? simplify = TooBig( hull.Points )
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
