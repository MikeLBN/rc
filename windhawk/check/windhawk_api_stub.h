// Minimal stand-ins for the Windhawk API, only so CI can compile-check the mod.
// The real definitions come from Windhawk when it compiles the mod on your PC.
#pragma once
#include <windows.h>
BOOL Wh_SetFunctionHook(void* targetFunction, void* hookFunction, void** originalFunction);
PCWSTR Wh_GetStringSetting(PCWSTR valueName, ...);
void Wh_FreeStringSetting(PCWSTR string);
int Wh_GetIntSetting(PCWSTR valueName, ...);
#define Wh_Log(...) ((void)0)
