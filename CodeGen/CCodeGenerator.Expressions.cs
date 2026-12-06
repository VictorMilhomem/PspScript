using System.Globalization;
using PspScript.Ast;
using PspScript.Semantics;

namespace PspScript.CodeGen;

public sealed partial class CCodeGenerator
{
    // ========================================================================
    // Expression Emission
    // ========================================================================

    private string EmitExpr(Expr expr, EmissionContext ctx)
    {
        return expr switch
        {
            IntLiteralExpr intLit => intLit.Value.ToString(CultureInfo.InvariantCulture),
            FloatLiteralExpr floatLit => CSourceWriter.FormatFloat(floatLit.Value),
            TimeLiteralExpr timeLit => CSourceWriter.FormatFloat(timeLit.Seconds),
            ColorLiteralExpr colorLit => CSourceWriter.FormatColor(colorLit.AbgrValue),
            StringLiteralExpr strLit => $"\"{CTypeMapper.EscapeCString(strLit.Text)}\"",
            BooleanLiteralExpr boolLit => boolLit.Value ? "true" : "false",
            NullLiteralExpr => _model.GetTypeOrDefault(expr) is FunctionType ? "NULL" : "PSPS_NULL_REF",
            SelfExpr => "self_ref",
            VecLiteralExpr vecLit => EmitVecLiteralExpr(vecLit, ctx),
            IdentifierExpr idExpr => EmitIdentifierExpr(idExpr, ctx),
            UnaryExpr unaryExpr => EmitUnaryExpr(unaryExpr, ctx),
            BinaryExpr binaryExpr => EmitBinaryExpr(binaryExpr, ctx),
            TernaryExpr ternaryExpr => $"(({EmitExpr(ternaryExpr.Condition, ctx)}) ? ({EmitExpr(ternaryExpr.WhenTrue, ctx)}) : ({EmitExpr(ternaryExpr.WhenFalse, ctx)}))",
            MatchExpr matchExpr => EmitMatchExpr(matchExpr, ctx),
            FieldAccessExpr fieldExpr => EmitFieldAccessExpr(fieldExpr, ctx),
            IndexAccessExpr indexExpr => $"{EmitExpr(indexExpr.Target, ctx)}[{EmitExpr(indexExpr.Index, ctx)}]",
            CallExpr callExpr => EmitCallExpr(callExpr, ctx),
            LambdaExpr lambdaExpr => _model.TryGetLambdaId(lambdaExpr, out int lambdaId) ? $"psps_lambda_{lambdaId}" : "NULL",
            _ => "0"
        };
    }

    private string EmitVecLiteralExpr(VecLiteralExpr vecLit, EmissionContext ctx)
    {
        var args = vecLit.Components
            .Select(c => $"(float)({EmitExpr(c, ctx)})")
            .ToArray();

        return args.Length switch
        {
            2 => $"vec2_make({args[0]}, {args[1]})",
            3 => $"vec3_make({args[0]}, {args[1]}, {args[2]})",
            4 => $"rect_make({args[0]}, {args[1]}, {args[2]}, {args[3]})",
            _ => "vec2_make(0.0f, 0.0f)"
        };
    }

    private string EmitIdentifierExpr(IdentifierExpr idExpr, EmissionContext ctx)
    {
        string name = idExpr.Name;

        if (ctx.FrameArenaPointerLocals.Contains(name))
            return $"(*{name})";

        if (ctx.LocalVariables.Contains(name))
            return name;

        if (ctx.CurrentActor is not null && ctx.CurrentActor.Fields.ContainsKey(name))
            return $"self->{name}";

        if (ctx.CurrentState is not null && ctx.CurrentState.Fields.ContainsKey(name))
            return $"self->{name}";

        if (_symbols.Constants.ContainsKey(name))
            return $"g_const_{name}";

        if (_symbols.Assets.ContainsKey(name))
            return $"g_asset_{name}";

        if (_symbols.Actors.TryGetValue(name, out var actorSym) && actorSym.IsSingleton)
            return $"{actorSym.Name}_singleton_ref()";

        if (_symbols.Globals.TryGetValue(name, out var gSym) && gSym.Scope == MemoryScope.Global)
            return $"g_globals.{name}";

        if (_symbols.Functions.TryGetValue(name, out var fnSym) && !fnSym.IsBuiltin)
            return $"psps_fn_{name}";

        return name;
    }

    private string EmitUnaryExpr(UnaryExpr unaryExpr, EmissionContext ctx)
    {
        var operandType = _model.GetTypeOrDefault(unaryExpr.Operand);
        string operand = EmitExpr(unaryExpr.Operand, ctx);

        if (unaryExpr.Operator == UnaryOp.Negate)
        {
            if (operandType == ResolvedType.Vec2)
                return $"vec2_neg({operand})";
            if (operandType == ResolvedType.Vec3)
                return $"vec3_neg({operand})";
            return $"(-({operand}))";
        }

        if (unaryExpr.Operator == UnaryOp.BitNot)
        {
            return $"(~({operand}))";
        }

        return $"(!({operand}))";
    }

    private string EmitBinaryExpr(BinaryExpr binaryExpr, EmissionContext ctx)
    {
        var leftType = _model.GetTypeOrDefault(binaryExpr.Left);
        var rightType = _model.GetTypeOrDefault(binaryExpr.Right);
        string left = EmitExpr(binaryExpr.Left, ctx);
        string right = EmitExpr(binaryExpr.Right, ctx);

        if (leftType.IsVector || rightType.IsVector)
        {
            var vecType = leftType.IsVector ? leftType : rightType;
            string prefix = vecType == ResolvedType.Vec3 ? "vec3" : "vec2";

            switch (binaryExpr.Op)
            {
                case BinaryOp.Add:
                    return $"{prefix}_add({left}, {right})";
                case BinaryOp.Sub:
                    return $"{prefix}_sub({left}, {right})";
                case BinaryOp.Mul when leftType.IsVector && rightType.IsNumeric:
                    return $"{prefix}_scale({left}, (float)({right}))";
                case BinaryOp.Mul when leftType.IsNumeric && rightType.IsVector:
                    return $"{prefix}_scale({right}, (float)({left}))";
                case BinaryOp.Mul:
                    return $"{prefix}_mul({left}, {right})";
                case BinaryOp.Div when leftType.IsVector && rightType.IsNumeric:
                    return $"{prefix}_scale({left}, 1.0f / (float)({right}))";
                case BinaryOp.Div:
                    return $"{prefix}_div({left}, {right})";
            }
        }

        if ((leftType is ActorRefType or NullType) && (rightType is ActorRefType or NullType))
        {
            if (binaryExpr.Op == BinaryOp.Equal)
                return $"psps_ref_equals({left}, {right})";
            if (binaryExpr.Op == BinaryOp.NotEqual)
                return $"(!psps_ref_equals({left}, {right}))";
        }

        if (binaryExpr.Op == BinaryOp.Mod && (leftType.IsFloat || rightType.IsFloat))
        {
            return $"fmodf((float)({left}), (float)({right}))";
        }

        string cOp = binaryExpr.Op switch
        {
            BinaryOp.Add => "+",
            BinaryOp.Sub => "-",
            BinaryOp.Mul => "*",
            BinaryOp.Div => "/",
            BinaryOp.Mod => "%",
            BinaryOp.ShiftLeft => "<<",
            BinaryOp.ShiftRight => ">>",
            BinaryOp.BitAnd => "&",
            BinaryOp.BitXor => "^",
            BinaryOp.BitOr => "|",
            BinaryOp.Equal => "==",
            BinaryOp.NotEqual => "!=",
            BinaryOp.Less => "<",
            BinaryOp.LessEqual => "<=",
            BinaryOp.Greater => ">",
            BinaryOp.GreaterEqual => ">=",
            BinaryOp.LogicalAnd => "&&",
            BinaryOp.LogicalOr => "||",
            _ => "+"
        };

        return $"({left} {cOp} {right})";
    }

    private string EmitFieldAccessExpr(FieldAccessExpr fieldExpr, EmissionContext ctx)
    {
        if (fieldExpr.Target is IdentifierExpr enumId &&
            _symbols.Enums.ContainsKey(enumId.Name))
        {
            return $"{enumId.Name}_{fieldExpr.FieldName}";
        }

        var targetType = _model.GetTypeOrDefault(fieldExpr.Target);
        string field = fieldExpr.FieldName;

        if (fieldExpr.Target is IdentifierExpr idTarget &&
            idTarget.Name == ctx.ActiveMessageParamName)
        {
            return $"{idTarget.Name}->{field}";
        }

        if (targetType is ActorRefType actorRef)
        {
            if (fieldExpr.Target is SelfExpr && ctx.CurrentActor is not null)
            {
                return $"self->{field}";
            }

            string handleExpr = EmitExpr(fieldExpr.Target, ctx);
            return $"{actorRef.ActorName}_resolve_mut({handleExpr})->{field}";
        }

        if (targetType == ResolvedType.Rect && field == "center")
        {
            return $"psps_rect_center({EmitExpr(fieldExpr.Target, ctx)})";
        }

        if (targetType == ResolvedType.Color && field is "r" or "g" or "b" or "a")
        {
            return $"psps_color_{field}({EmitExpr(fieldExpr.Target, ctx)})";
        }

        if (targetType is FixedArrayType fixedArr && field is "len" or "length" or "capacity")
        {
            return fixedArr.Length.ToString(CultureInfo.InvariantCulture);
        }

        if (targetType is AssetType { AssetKind: "tilemap" } &&
            field is "cols" or "rows" or "tile_size" or "layer_count")
        {
            return $"(int32_t)({EmitExpr(fieldExpr.Target, ctx)}.{field})";
        }

        return $"{EmitExpr(fieldExpr.Target, ctx)}.{field}";
    }

    private string EmitCallExpr(CallExpr callExpr, EmissionContext ctx)
    {
        if (callExpr.Callee is FieldAccessExpr memberAccess)
        {
            var receiverType = _model.GetTypeOrDefault(memberAccess.Target);
            string receiverExpr = EmitExpr(memberAccess.Target, ctx);
            string method = memberAccess.FieldName;

            if (receiverType == ResolvedType.Timer)
            {
                return method switch
                {
                    "elapsed" or "ready" => $"psps_timer_elapsed(&({receiverExpr}))",
                    "reset" when callExpr.Arguments.Count == 1 =>
                        $"psps_timer_start(&({receiverExpr}), {FormatSecondsValue(callExpr.Arguments[0], _model.GetTypeOrDefault(callExpr.Arguments[0]), ctx)})",
                    "reset" => $"psps_timer_reset(&({receiverExpr}))",
                    _ => "false"
                };
            }

            if (receiverType.IsVector)
            {
                string prefix = receiverType == ResolvedType.Vec3 ? "vec3" : "vec2";
                return method switch
                {
                    "length" => $"{prefix}_len({receiverExpr})",
                    "normalized" => $"{prefix}_normalize({receiverExpr})",
                    "dot" when callExpr.Arguments.Count == 1 =>
                        $"{prefix}_dot({receiverExpr}, {EmitExpr(callExpr.Arguments[0], ctx)})",
                    _ => "0.0f"
                };
            }

            if (receiverType == ResolvedType.Rect)
            {
                return method switch
                {
                    "overlaps" when callExpr.Arguments.Count == 1 =>
                        $"psps_rect_overlaps({receiverExpr}, {EmitExpr(callExpr.Arguments[0], ctx)})",
                    "contains" when callExpr.Arguments.Count == 1 =>
                        $"psps_rect_contains({receiverExpr}, {EmitExpr(callExpr.Arguments[0], ctx)})",
                    _ => "false"
                };
            }

            if (receiverType is AssetType { AssetKind: "sound" })
            {
                return method switch
                {
                    "play" when callExpr.Arguments.Count == 0 =>
                        $"psps_audio_play_sound(&({receiverExpr}), 1.0f)",
                    "play" when callExpr.Arguments.Count == 1 =>
                        $"psps_audio_play_sound(&({receiverExpr}), (float)({EmitExpr(callExpr.Arguments[0], ctx)}))",
                    _ => "(void)0"
                };
            }

            if (receiverType is AssetType { AssetKind: "music" })
            {
                return method switch
                {
                    "play" when callExpr.Arguments.Count == 0 =>
                        $"psps_audio_play_music(&({receiverExpr}), 1.0f)",
                    "play" when callExpr.Arguments.Count == 1 =>
                        $"psps_audio_play_music(&({receiverExpr}), (float)({EmitExpr(callExpr.Arguments[0], ctx)}))",
                    "stop" => "psps_audio_stop_music()",
                    "pause" => "psps_audio_pause_music()",
                    "resume" => "psps_audio_resume_music()",
                    _ => "(void)0"
                };
            }

            if (receiverType is AssetType { AssetKind: "tilemap" })
            {
                return method switch
                {
                    "draw" when callExpr.Arguments.Count == 0 =>
                        $"psps_baked_tilemap_draw(&({receiverExpr}), vec2_make(0.0f, 0.0f))",
                    "draw" when callExpr.Arguments.Count == 1 =>
                        $"psps_baked_tilemap_draw(&({receiverExpr}), {EmitExpr(callExpr.Arguments[0], ctx)})",
                    "draw_layer" when callExpr.Arguments.Count == 1 =>
                        $"psps_baked_tilemap_draw_layer(&({receiverExpr}), (int32_t)({EmitExpr(callExpr.Arguments[0], ctx)}), vec2_make(0.0f, 0.0f))",
                    "draw_layer" when callExpr.Arguments.Count == 2 =>
                        $"psps_baked_tilemap_draw_layer(&({receiverExpr}), (int32_t)({EmitExpr(callExpr.Arguments[0], ctx)}), {EmitExpr(callExpr.Arguments[1], ctx)})",
                    "get_tile" when callExpr.Arguments.Count == 3 =>
                        $"psps_baked_tilemap_get_tile(&({receiverExpr}), (int32_t)({EmitExpr(callExpr.Arguments[0], ctx)}), (int32_t)({EmitExpr(callExpr.Arguments[1], ctx)}), (int32_t)({EmitExpr(callExpr.Arguments[2], ctx)}))",
                    "set_tile" when callExpr.Arguments.Count == 4 =>
                        $"psps_baked_tilemap_set_tile(&({receiverExpr}), (int32_t)({EmitExpr(callExpr.Arguments[0], ctx)}), (int32_t)({EmitExpr(callExpr.Arguments[1], ctx)}), (int32_t)({EmitExpr(callExpr.Arguments[2], ctx)}), (int32_t)({EmitExpr(callExpr.Arguments[3], ctx)}))",
                    "is_solid" when callExpr.Arguments.Count == 2 =>
                        $"psps_baked_tilemap_is_solid(&({receiverExpr}), (int32_t)({EmitExpr(callExpr.Arguments[0], ctx)}), (int32_t)({EmitExpr(callExpr.Arguments[1], ctx)}))",
                    "set_solid" when callExpr.Arguments.Count == 3 =>
                        $"psps_baked_tilemap_set_solid(&({receiverExpr}), (int32_t)({EmitExpr(callExpr.Arguments[0], ctx)}), (int32_t)({EmitExpr(callExpr.Arguments[1], ctx)}), {EmitExpr(callExpr.Arguments[2], ctx)})",
                    "collides_rect" when callExpr.Arguments.Count == 1 =>
                        $"psps_baked_tilemap_collides_rect(&({receiverExpr}), {EmitExpr(callExpr.Arguments[0], ctx)})",
                    "reset" =>
                        $"psps_baked_tilemap_reset(&({receiverExpr}))",
                    _ => "(void)0"
                };
            }

            if (receiverType is ActorRefType actorRef &&
                _symbols.Actors.TryGetValue(actorRef.ActorName, out var actorSym) &&
                actorSym.Methods.ContainsKey(method))
            {
                var argStrings = new List<string>(callExpr.Arguments.Count + 2);
                if (memberAccess.Target is SelfExpr && ctx.CurrentActor is not null)
                {
                    argStrings.Add("self");
                    argStrings.Add("self_ref");
                }
                else
                {
                    argStrings.Add($"{actorRef.ActorName}_resolve_mut({receiverExpr})");
                    argStrings.Add(receiverExpr);
                }

                foreach (var arg in callExpr.Arguments)
                {
                    argStrings.Add(EmitExpr(arg, ctx));
                }

                return $"{actorRef.ActorName}_{method}({string.Join(", ", argStrings)})";
            }

            if (_model.GetTypeOrDefault(memberAccess) is FunctionType fieldFnType)
            {
                string fieldCallee = EmitFieldAccessExpr(memberAccess, ctx);
                return EmitFunctionPointerCall(fieldCallee, fieldFnType, callExpr.Arguments, ctx);
            }
        }

        if (callExpr.Callee is IdentifierExpr funcId)
        {
            string name = funcId.Name;

            if (ctx.FrameArenaPointerLocals.Contains(name) || ctx.LocalVariables.Contains(name))
            {
                if (_model.GetTypeOrDefault(funcId) is FunctionType localFnType)
                {
                    return EmitFunctionPointerCall(EmitIdentifierExpr(funcId, ctx), localFnType, callExpr.Arguments, ctx);
                }
            }

            if (ctx.CurrentActor is not null)
            {
                if (ctx.CurrentActor.Methods.ContainsKey(name))
                {
                    var args = new List<string> { "self", "self_ref" };
                    args.AddRange(callExpr.Arguments.Select(a => EmitExpr(a, ctx)));
                    return $"{ctx.CurrentActor.Name}_{name}({string.Join(", ", args)})";
                }
                if (ctx.CurrentActor.Fields.TryGetValue(name, out var actorField) && actorField.Type is FunctionType actorFnType)
                {
                    return EmitFunctionPointerCall($"self->{name}", actorFnType, callExpr.Arguments, ctx);
                }
            }

            if (ctx.CurrentState is not null)
            {
                if (ctx.CurrentState.Methods.ContainsKey(name))
                {
                    var args = new List<string> { "self" };
                    args.AddRange(callExpr.Arguments.Select(a => EmitExpr(a, ctx)));
                    return $"State_{ctx.CurrentState.Name}_{name}({string.Join(", ", args)})";
                }
                if (ctx.CurrentState.Fields.TryGetValue(name, out var stateField) && stateField.Type is FunctionType stateFnType)
                {
                    return EmitFunctionPointerCall($"self->{name}", stateFnType, callExpr.Arguments, ctx);
                }
            }

            if (_symbols.Functions.TryGetValue(name, out var fnSym))
            {
                if (fnSym.IsBuiltin)
                {
                    return EmitBuiltinIntrinsicCall(name, callExpr.Arguments, ctx);
                }

                string joinedArgs = string.Join(", ", callExpr.Arguments.Select(a => EmitExpr(a, ctx)));
                return $"psps_fn_{name}({joinedArgs})";
            }

            if (_symbols.Globals.TryGetValue(name, out var globalVar) && globalVar.Type is FunctionType globalFnType)
            {
                return EmitFunctionPointerCall(EmitIdentifierExpr(funcId, ctx), globalFnType, callExpr.Arguments, ctx);
            }

            string fallbackArgs = string.Join(", ", callExpr.Arguments.Select(a => EmitExpr(a, ctx)));
            return $"psps_fn_{name}({fallbackArgs})";
        }

        if (_model.GetTypeOrDefault(callExpr.Callee) is FunctionType exprFnType)
        {
            return EmitFunctionPointerCall(EmitExpr(callExpr.Callee, ctx), exprFnType, callExpr.Arguments, ctx);
        }

        return "0";
    }

    private string EmitFunctionPointerCall(string calleeCode, FunctionType fnType, IReadOnlyList<Expr> args, EmissionContext ctx)
    {
        string joinedArgs = string.Join(", ", args.Select(a => EmitExpr(a, ctx)));
        if (fnType.ReturnType == ResolvedType.Void)
        {
            return $"(({calleeCode}) != NULL ? ({calleeCode})({joinedArgs}) : (void)0)";
        }
        return $"({calleeCode})({joinedArgs})";
    }

    private string EmitBuiltinIntrinsicCall(string name, IReadOnlyList<Expr> args, EmissionContext ctx)
    {
        var emitted = args.Select(a => EmitExpr(a, ctx)).ToList();

        return name switch
        {
            "sprite" when emitted.Count == 2 =>
                $"psps_draw_sprite({emitted[0]}, {emitted[1]}, PSPS_COLOR_WHITE)",
            "sprite" when emitted.Count >= 3 =>
                $"psps_draw_sprite({emitted[0]}, {emitted[1]}, {emitted[2]})",

            "draw_subsprite" when emitted.Count >= 3 =>
                EmitDrawSubspriteCall(args, emitted),

            "draw_tilemap" when emitted.Count == 5 =>
                $"psps_draw_tilemap({emitted[0]}, &(psps_tilemap_t){{ .tiles = (const uint8_t*)({emitted[1]}), .cols = (uint16_t)({emitted[2]}), .rows = (uint16_t)({emitted[3]}), .tile_size = (uint16_t)({emitted[4]}) }}, vec2_make(0.0f, 0.0f), PSPS_COLOR_WHITE)",
            "draw_tilemap" when emitted.Count >= 6 =>
                $"psps_draw_tilemap({emitted[0]}, &(psps_tilemap_t){{ .tiles = (const uint8_t*)({emitted[1]}), .cols = (uint16_t)({emitted[2]}), .rows = (uint16_t)({emitted[3]}), .tile_size = (uint16_t)({emitted[4]}) }}, {emitted[5]}, PSPS_COLOR_WHITE)",

            "set_camera" when emitted.Count == 1 =>
                $"psps_video_set_camera({emitted[0]})",
            "get_camera" =>
                "psps_video_get_camera()",
            "set_camera_enabled" when emitted.Count == 1 =>
                $"psps_video_set_camera_enabled({emitted[0]})",

            "draw_rect" when emitted.Count >= 2 =>
                $"psps_draw_rect({emitted[0]}, {emitted[1]})",

            "draw_text" when emitted.Count == 2 =>
                $"psps_draw_text({emitted[0]}, {emitted[1]}, PSPS_COLOR_WHITE)",
            "draw_text" when emitted.Count == 3 =>
                $"psps_draw_text({emitted[0]}, {emitted[1]}, {emitted[2]})",
            "draw_text" when emitted.Count >= 4 =>
                $"psps_draw_text_scaled({emitted[0]}, {emitted[1]}, (int)({emitted[3]}), {emitted[2]})",

            "draw_number" when emitted.Count == 2 =>
                $"psps_draw_number((int32_t)({emitted[0]}), {emitted[1]}, PSPS_COLOR_WHITE, 1)",
            "draw_number" when emitted.Count == 3 =>
                $"psps_draw_number((int32_t)({emitted[0]}), {emitted[1]}, {emitted[2]}, 1)",
            "draw_number" when emitted.Count >= 4 =>
                $"psps_draw_number((int32_t)({emitted[0]}), {emitted[1]}, {emitted[2]}, (int)({emitted[3]}))",

            "draw_text_bytes" when emitted.Count == 4 =>
                $"psps_draw_text_bytes((const uint8_t*)({emitted[0]}), (int32_t)({emitted[1]}), {emitted[2]}, {emitted[3]}, 1)",
            "draw_text_bytes" when emitted.Count >= 5 =>
                $"psps_draw_text_bytes((const uint8_t*)({emitted[0]}), (int32_t)({emitted[1]}), {emitted[2]}, {emitted[3]}, (int)({emitted[4]}))",

            "set_bitmap_font" when emitted.Count >= 3 =>
                $"psps_set_bitmap_font((const uint8_t*)({emitted[0]}), (const uint8_t*)({emitted[1]}), (const uint8_t*)({emitted[2]}))",

            "file_open" when emitted.Count >= 2 =>
                $"psps_file_open((int32_t)({emitted[0]}), {emitted[1]})",
            "file_read" when emitted.Count >= 4 =>
                $"psps_file_read((int32_t)({emitted[0]}), (int32_t)({emitted[1]}), (uint8_t*)({emitted[2]}), (int32_t)({emitted[3]}))",
            "file_write" when emitted.Count >= 3 =>
                $"psps_file_write({emitted[0]}, (const uint8_t*)({emitted[1]}), (int32_t)({emitted[2]}))",
            "file_read_all" when emitted.Count >= 3 =>
                $"psps_file_read_all({emitted[0]}, (uint8_t*)({emitted[1]}), (int32_t)({emitted[2]}))",

            "dyn_texture_init" when emitted.Count >= 3 =>
                $"psps_dyn_texture_init((int32_t)({emitted[0]}), (int32_t)({emitted[1]}), (int32_t)({emitted[2]}))",
            "dyn_texture_upload" when emitted.Count >= 3 =>
                $"psps_dyn_texture_upload((int32_t)({emitted[0]}), (const uint32_t*)({emitted[1]}), (int32_t)({emitted[2]}))",
            "dyn_texture_draw" when emitted.Count >= 3 =>
                $"psps_dyn_texture_draw((int32_t)({emitted[0]}), {emitted[1]}, {emitted[2]})",

            "clear_screen" when emitted.Count >= 1 =>
                $"psps_clear_screen({emitted[0]})",

            "save_game" =>
                "psps_save_write(PSPS_SAVE_GAME_ID, PSPS_SAVE_TITLE, &g_globals, sizeof(g_globals))",
            "load_game" =>
                "psps_save_read(PSPS_SAVE_GAME_ID, &g_globals, sizeof(g_globals))",

            "play_sound" when emitted.Count == 1 =>
                $"psps_audio_play_sound(&({emitted[0]}), 1.0f)",
            "play_sound" when emitted.Count >= 2 =>
                $"psps_audio_play_sound(&({emitted[0]}), (float)({emitted[1]}))",
            "play_music" when emitted.Count == 1 =>
                $"psps_audio_play_music(&({emitted[0]}), 1.0f)",
            "play_music" when emitted.Count >= 2 =>
                $"psps_audio_play_music(&({emitted[0]}), (float)({emitted[1]}))",
            "play_pcm_s8" when emitted.Count >= 4 =>
                $"psps_audio_play_pcm_s8((const int8_t*)({emitted[0]}), (uint32_t)({emitted[1]}), (uint8_t)({emitted[2]}), (float)({emitted[3]}))",
            "play_pcm_music_s8" when emitted.Count >= 4 =>
                $"psps_audio_play_pcm_music_s8((const int8_t*)({emitted[0]}), (uint32_t)({emitted[1]}), (uint8_t)({emitted[2]}), (float)({emitted[3]}))",
            "stop_music" =>
                "psps_audio_stop_music()",
            "set_master_volume" when emitted.Count >= 1 =>
                $"psps_audio_set_master_volume((float)({emitted[0]}))",
            "stop_all_sounds" =>
                "psps_audio_stop_all_sounds()",

            "button_pressed" when emitted.Count >= 1 =>
                $"psps_input_pressed((uint32_t)({emitted[0]}))",

            "button_held" when emitted.Count >= 1 =>
                $"psps_input_down((uint32_t)({emitted[0]}))",

            "sin" when emitted.Count == 1 => $"sinf((float)({emitted[0]}))",
            "cos" when emitted.Count == 1 => $"cosf((float)({emitted[0]}))",
            "sqrt" when emitted.Count == 1 => $"sqrtf((float)({emitted[0]}))",
            "abs" when emitted.Count == 1 => $"fabsf((float)({emitted[0]}))",
            "floor" when emitted.Count == 1 => $"((int32_t)floorf((float)({emitted[0]})))",
            "min" when emitted.Count == 2 => $"fminf((float)({emitted[0]}), (float)({emitted[1]}))",
            "max" when emitted.Count == 2 => $"fmaxf((float)({emitted[0]}), (float)({emitted[1]}))",
            "clamp" when emitted.Count == 3 =>
                $"fminf(fmaxf((float)({emitted[0]}), (float)({emitted[1]})), (float)({emitted[2]}))",
            "lerp" when emitted.Count == 3 =>
                $"((float)({emitted[0]}) + ((float)({emitted[1]}) - (float)({emitted[0]})) * (float)({emitted[2]}))",

            "vec2" when emitted.Count == 2 =>
                $"vec2_make((float)({emitted[0]}), (float)({emitted[1]}))",
            "vec3" when emitted.Count == 3 =>
                $"vec3_make((float)({emitted[0]}), (float)({emitted[1]}), (float)({emitted[2]}))",
            "rect" when emitted.Count == 4 =>
                $"rect_make((float)({emitted[0]}), (float)({emitted[1]}), (float)({emitted[2]}), (float)({emitted[3]}))",

            "print" when emitted.Count >= 1 =>
                $"printf(\"%s\\n\", {emitted[0]})",

            _ => $"/* intrinsic {name} */ (void)0"
        };
    }

    private string FormatMatchPatternC(MatchPattern pattern) => pattern switch
    {
        EnumVariantPattern ev => $"{ev.EnumName}_{ev.VariantName}",
        IntLiteralPattern il => il.Value.ToString(CultureInfo.InvariantCulture),
        ConstPattern cp when _model.ResolvedConstPatterns.TryGetValue(cp, out var cv) => cv switch
        {
            IntConstValue icv => icv.Value.ToString(CultureInfo.InvariantCulture),
            EnumConstValue ecv => $"{ecv.EnumName}_{ecv.VariantName}",
            _ => "0"
        },
        _ => "0"
    };

    private string EmitMatchExpr(MatchExpr matchExpr, EmissionContext ctx)
    {
        if (matchExpr.Arms.Count == 0)
            return "0";

        if (matchExpr.Arms.Count == 1)
            return $"({EmitExpr(matchExpr.Arms[0].Value, ctx)})";

        string scrutineeCode = EmitExpr(matchExpr.Scrutinee, ctx);
        string acc = $"({EmitExpr(matchExpr.Arms[^1].Value, ctx)})";

        for (int i = matchExpr.Arms.Count - 2; i >= 0; i--)
        {
            var arm = matchExpr.Arms[i];
            string armVal = EmitExpr(arm.Value, ctx);
            if (arm.Patterns.Any(static p => p is WildcardPattern))
            {
                acc = $"({armVal})";
                continue;
            }

            string cond = string.Join(
                " || ",
                arm.Patterns.Select(p => $"(({scrutineeCode}) == {FormatMatchPatternC(p)})")
            );
            acc = $"(({cond}) ? ({armVal}) : ({acc}))";
        }

        return acc;
    }

    private static string FormatConstValueC(ResolvedType type, ConstValue value)
    {
        return value switch
        {
            IntConstValue iv => type == ResolvedType.F32
                ? CSourceWriter.FormatFloat(iv.Value)
                : $"({CTypeMapper.FormatCType(type)}){iv.Value.ToString(CultureInfo.InvariantCulture)}",
            FloatConstValue fv => CSourceWriter.FormatFloat(fv.Value),
            BoolConstValue bv => bv.Value ? "true" : "false",
            ColorConstValue cv => CSourceWriter.FormatColor(cv.AbgrValue),
            TimeConstValue tv => $"{{ .remaining = {CSourceWriter.FormatFloat(tv.Seconds)}, .duration = {CSourceWriter.FormatFloat(tv.Seconds)} }}",
            StringConstValue sv => $"\"{CTypeMapper.EscapeCString(sv.Value)}\"",
            EnumConstValue ev => $"{ev.EnumName}_{ev.VariantName}",
            VecConstValue vv => vv.Components.Count switch
            {
                2 => $"{{ .x = {CSourceWriter.FormatFloat(vv.Components[0])}, .y = {CSourceWriter.FormatFloat(vv.Components[1])} }}",
                3 => $"{{ .x = {CSourceWriter.FormatFloat(vv.Components[0])}, .y = {CSourceWriter.FormatFloat(vv.Components[1])}, .z = {CSourceWriter.FormatFloat(vv.Components[2])} }}",
                4 => $"{{ .x = {CSourceWriter.FormatFloat(vv.Components[0])}, .y = {CSourceWriter.FormatFloat(vv.Components[1])}, .w = {CSourceWriter.FormatFloat(vv.Components[2])}, .h = {CSourceWriter.FormatFloat(vv.Components[3])} }}",
                _ => "{ 0 }"
            },
            _ => "0"
        };
    }

    private string EmitDrawSubspriteCall(IReadOnlyList<Expr> args, List<string> emitted)
    {
        if (emitted.Count == 3)
        {
            return $"psps_draw_subsprite({emitted[0]}, {emitted[1]}, {emitted[2]}, PSPS_COLOR_WHITE)";
        }

        ResolvedType arg3Type = _model.GetTypeOrDefault(args[3]);
        if (arg3Type == ResolvedType.Bool)
        {
            string flipX = emitted[3];
            string flipY = emitted.Count >= 5 ? emitted[4] : "false";
            return $"psps_draw_subsprite_ex({emitted[0]}, {emitted[1]}, {emitted[2]}, PSPS_COLOR_WHITE, {flipX}, {flipY})";
        }

        if (emitted.Count == 4)
        {
            return $"psps_draw_subsprite({emitted[0]}, {emitted[1]}, {emitted[2]}, {emitted[3]})";
        }

        string tint = emitted[3];
        string fx = emitted[4];
        string fy = emitted.Count >= 6 ? emitted[5] : "false";
        return $"psps_draw_subsprite_ex({emitted[0]}, {emitted[1]}, {emitted[2]}, {tint}, {fx}, {fy})";
    }
}
