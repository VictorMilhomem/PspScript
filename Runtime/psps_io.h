#ifndef PSPS_IO_H
#define PSPS_IO_H

#include <stdint.h>
#include <stdbool.h>
#include <stdio.h>

/* ============================================================================
 * PSPScript Static-Slot Binary File I/O Runtime (Zero Heap Allocation)
 * ============================================================================
 * Provides fixed-slot binary file streaming and whole-file read/write into
 * caller-supplied static buffers. Zero dynamic allocation (no malloc/free).
 * On Sony PSP / PPSSPP (__PSP__), resolves relative paths against argv[0]'s
 * EBOOT directory and uses native sceIoOpen/sceIoRead/sceIoWrite syscalls.
 * ============================================================================ */

#define PSPS_IO_MAX_SLOTS 8

void    psps_io_init(int argc, char* argv[]);
bool    psps_file_open(int32_t slot, const char* path);
int32_t psps_file_read(int32_t slot, int32_t offset, uint8_t* dst, int32_t length);
bool    psps_file_write(const char* path, const uint8_t* src, int32_t length);
int32_t psps_file_read_all(const char* path, uint8_t* dst, int32_t max_len);
void    psps_io_shutdown(void);

#endif /* PSPS_IO_H */

#ifdef PSPS_IO_IMPLEMENTATION
#ifndef PSPS_IO_IMPL_INCLUDED
#define PSPS_IO_IMPL_INCLUDED

#include <string.h>
#include <unistd.h>
#ifdef __PSP__
#include <pspiofilemgr.h>
static SceUID  g_psps_io_slots[PSPS_IO_MAX_SLOTS];
static bool    g_psps_io_open[PSPS_IO_MAX_SLOTS];
#else
#include <sys/stat.h>
static FILE*   g_psps_io_slots[PSPS_IO_MAX_SLOTS];
#endif
static int32_t g_psps_io_base_off[PSPS_IO_MAX_SLOTS];

static char g_psps_base_dir[256];

void psps_io_init(int argc, char* argv[]) {
    g_psps_base_dir[0] = '\0';
    if (argc > 0 && argv != NULL && argv[0] != NULL) {
        const char* p = argv[0];
        const char* last_slash = strrchr(p, '/');
        const char* last_bslash = strrchr(p, '\\');
        if (last_bslash != NULL && (last_slash == NULL || last_bslash > last_slash)) {
            last_slash = last_bslash;
        }
        if (last_slash != NULL) {
            size_t dlen = (size_t)(last_slash - p) + 1u;
            if (dlen < sizeof(g_psps_base_dir)) {
                memcpy(g_psps_base_dir, p, dlen);
                g_psps_base_dir[dlen] = '\0';
#ifdef __PSP__
                sceIoChdir(g_psps_base_dir);
#endif
            }
        }
    }
    /* SDL2main on PSP invokes SDL_main(0, NULL); fall back to getcwd()! */
    if (g_psps_base_dir[0] == '\0') {
        if (getcwd(g_psps_base_dir, sizeof(g_psps_base_dir) - 2u) != NULL) {
            size_t l = strlen(g_psps_base_dir);
            if (l > 0u && g_psps_base_dir[l - 1u] != '/' && g_psps_base_dir[l - 1u] != '\\') {
                g_psps_base_dir[l] = '/';
                g_psps_base_dir[l + 1u] = '\0';
            }
        }
    }
}

static bool psps_io_is_abs(const char* path) {
    if (path == NULL || path[0] == '\0') return false;
    if (path[0] == '/' || path[0] == '\\') return true;
    /* Check PSP device prefix like ms0:/, host0:/, ef0:/ */
    for (size_t i = 0u; i < 8u && path[i] != '\0'; ++i) {
        if (path[i] == ':') return true;
    }
    return false;
}

static bool psps_io_join(char* out, size_t cap, const char* a, const char* b) {
    size_t la = strlen(a);
    size_t lb = strlen(b);
    if (la + lb + 1u > cap) return false;
    memcpy(out, a, la);
    memcpy(out + la, b, lb);
    out[la + lb] = '\0';
    return true;
}

static void psps_io_ensure_parent_dir(const char* path) {
    const char* slash = strrchr(path, '/');
    if (slash == NULL || slash == path) {
        return;
    }
    size_t dlen = (size_t)(slash - path);
    if (dlen >= 256u) {
        return;
    }
    char dir[256];
    memcpy(dir, path, dlen);
    dir[dlen] = '\0';
#ifdef __PSP__
    sceIoMkdir(dir, 0777);
#else
    mkdir(dir, 0777);
#endif
}

#ifdef __PSP__
static SceUID psps_io_open_read_candidates(const char* path) {
    char full[384];
    SceUID fd = -1;
    /* 1. Try path directly (relative to sceIoChdir / cwd) */
    fd = sceIoOpen(path, PSP_O_RDONLY, 0777);
    if (fd >= 0) return fd;
    /* 2. Try ./<path> and ../<path> (handles opening build/EBOOT.PBP directly!) */
    if (!psps_io_is_abs(path)) {
        if (psps_io_join(full, sizeof(full), "./", path)) {
            fd = sceIoOpen(full, PSP_O_RDONLY, 0777);
            if (fd >= 0) return fd;
        }
        if (psps_io_join(full, sizeof(full), "../", path)) {
            fd = sceIoOpen(full, PSP_O_RDONLY, 0777);
            if (fd >= 0) return fd;
        }
        /* 3. Try base_dir + path and base_dir + ../ + path */
        if (g_psps_base_dir[0] != '\0') {
            if (psps_io_join(full, sizeof(full), g_psps_base_dir, path)) {
                fd = sceIoOpen(full, PSP_O_RDONLY, 0777);
                if (fd >= 0) return fd;
            }
            char up[384];
            if (psps_io_join(up, sizeof(up), g_psps_base_dir, "../") &&
                psps_io_join(full, sizeof(full), up, path)) {
                fd = sceIoOpen(full, PSP_O_RDONLY, 0777);
                if (fd >= 0) return fd;
            }
        }
        /* 4. Try standard PSP Memory Stick / PSP Go paths via PSPS_SAVE_GAME_ID */
        #ifdef PSPS_SAVE_GAME_ID
        if (psps_io_join(full, sizeof(full), "ms0:/PSP/GAME/" PSPS_SAVE_GAME_ID "/", path)) {
            fd = sceIoOpen(full, PSP_O_RDONLY, 0777);
            if (fd >= 0) return fd;
        }
        if (psps_io_join(full, sizeof(full), "ef0:/PSP/GAME/" PSPS_SAVE_GAME_ID "/", path)) {
            fd = sceIoOpen(full, PSP_O_RDONLY, 0777);
            if (fd >= 0) return fd;
        }
        #endif
    }
    return -1;
}
#else
static FILE* psps_io_open_read_candidates(const char* path) {
    char full[384];
    FILE* f = fopen(path, "rb");
    if (f != NULL) return f;
    if (!psps_io_is_abs(path) && g_psps_base_dir[0] != '\0') {
        if (psps_io_join(full, sizeof(full), g_psps_base_dir, path)) {
            f = fopen(full, "rb");
            if (f != NULL) return f;
        }
        char up[384];
        if (psps_io_join(up, sizeof(up), g_psps_base_dir, "../") &&
            psps_io_join(full, sizeof(full), up, path)) {
            f = fopen(full, "rb");
            if (f != NULL) return f;
        }
    }
    return NULL;
}
#endif

static uint32_t psps_io_u32_le(const uint8_t* p) {
    return (uint32_t)p[0]
         | ((uint32_t)p[1] << 8)
         | ((uint32_t)p[2] << 16)
         | ((uint32_t)p[3] << 24);
}

#ifdef __PSP__
static SceUID psps_io_open_psar_entry(const char* path, int32_t* out_base_off) {
    SceUID fd = psps_io_open_read_candidates("EBOOT.PBP");
    if (fd < 0) return -1;
    uint8_t pbp_hdr[40];
    if (sceIoRead(fd, pbp_hdr, 40) < 40 ||
        pbp_hdr[0] != 0x00 || pbp_hdr[1] != 'P' || pbp_hdr[2] != 'B' || pbp_hdr[3] != 'P') {
        sceIoClose(fd);
        return -1;
    }
    uint32_t psar_off = psps_io_u32_le(pbp_hdr + 36);
    if (psar_off == 0u || sceIoLseek(fd, (SceOff)psar_off, PSP_SEEK_SET) < 0) {
        sceIoClose(fd);
        return -1;
    }
    uint8_t tbl_hdr[8];
    if (sceIoRead(fd, tbl_hdr, 8) < 8 ||
        tbl_hdr[0] != 'P' || tbl_hdr[1] != 'S' || tbl_hdr[2] != 'P' || tbl_hdr[3] != 'K') {
        sceIoClose(fd);
        return -1;
    }
    uint32_t count = psps_io_u32_le(tbl_hdr + 4);
    if (count > 32u) count = 32u;
    const char* base_name = strrchr(path, '/');
    base_name = (base_name != NULL) ? (base_name + 1) : path;
    for (uint32_t i = 0u; i < count; ++i) {
        uint8_t ent[40];
        if (sceIoRead(fd, ent, 40) < 40) break;
        ent[31] = '\0';
        const char* ename = (const char*)ent;
        const char* ebase = strrchr(ename, '/');
        ebase = (ebase != NULL) ? (ebase + 1) : ename;
        if (strcmp(ename, path) == 0 || strcmp(ebase, base_name) == 0) {
            *out_base_off = (int32_t)(psar_off + psps_io_u32_le(ent + 32));
            return fd;
        }
    }
    sceIoClose(fd);
    return -1;
}
#endif

bool psps_file_open(int32_t slot, const char* path) {
    if (slot < 0 || slot >= PSPS_IO_MAX_SLOTS || path == NULL) {
        return false;
    }
#ifdef __PSP__
    if (g_psps_io_open[slot]) {
        sceIoClose(g_psps_io_slots[slot]);
        g_psps_io_open[slot] = false;
    }
    g_psps_io_base_off[slot] = 0;
    SceUID fd = psps_io_open_read_candidates(path);
    if (fd < 0) {
        int32_t base_off = 0;
        fd = psps_io_open_psar_entry(path, &base_off);
        if (fd < 0) {
            return false;
        }
        g_psps_io_base_off[slot] = base_off;
    }
    g_psps_io_slots[slot] = fd;
    g_psps_io_open[slot] = true;
    return true;
#else
    if (g_psps_io_slots[slot] != NULL) {
        fclose(g_psps_io_slots[slot]);
        g_psps_io_slots[slot] = NULL;
    }
    g_psps_io_base_off[slot] = 0;
    g_psps_io_slots[slot] = psps_io_open_read_candidates(path);
    return g_psps_io_slots[slot] != NULL;
#endif
}

int32_t psps_file_read(int32_t slot, int32_t offset, uint8_t* dst, int32_t length) {
    if (slot < 0 || slot >= PSPS_IO_MAX_SLOTS || dst == NULL || offset < 0 || length <= 0) {
        return 0;
    }
#ifdef __PSP__
    if (!g_psps_io_open[slot]) {
        return 0;
    }
    if (sceIoLseek(g_psps_io_slots[slot], (SceOff)(g_psps_io_base_off[slot] + offset), PSP_SEEK_SET) < 0) {
        return 0;
    }
    int n = sceIoRead(g_psps_io_slots[slot], dst, (SceSize)length);
    return (n > 0) ? (int32_t)n : 0;
#else
    if (g_psps_io_slots[slot] == NULL) {
        return 0;
    }
    if (fseek(g_psps_io_slots[slot], (long)(g_psps_io_base_off[slot] + offset), SEEK_SET) != 0) {
        return 0;
    }
    size_t n = fread(dst, 1u, (size_t)length, g_psps_io_slots[slot]);
    return (int32_t)n;
#endif
}

bool psps_file_write(const char* path, const uint8_t* src, int32_t length) {
    if (path == NULL || src == NULL || length < 0) {
        return false;
    }
    char full[384];
    const char* target = path;
    if (!psps_io_is_abs(path) && g_psps_base_dir[0] != '\0') {
        if (psps_io_join(full, sizeof(full), g_psps_base_dir, path)) {
            target = full;
        }
    }
#ifdef __PSP__
    SceUID fd = sceIoOpen(target, PSP_O_WRONLY | PSP_O_CREAT | PSP_O_TRUNC, 0777);
    if (fd < 0) {
        psps_io_ensure_parent_dir(target);
        fd = sceIoOpen(target, PSP_O_WRONLY | PSP_O_CREAT | PSP_O_TRUNC, 0777);
    }
    if (fd < 0) {
        return false;
    }
    int n = (length == 0) ? 0 : sceIoWrite(fd, src, (SceSize)length);
    sceIoClose(fd);
    return n == length;
#else
    FILE* f = fopen(target, "wb");
    if (f == NULL) {
        psps_io_ensure_parent_dir(target);
        f = fopen(target, "wb");
    }
    if (f == NULL) {
        return false;
    }
    bool ok = (length == 0) || (fwrite(src, 1u, (size_t)length, f) == (size_t)length);
    fclose(f);
    return ok;
#endif
}

int32_t psps_file_read_all(const char* path, uint8_t* dst, int32_t max_len) {
    if (path == NULL || dst == NULL || max_len <= 0) {
        return -1;
    }
#ifdef __PSP__
    SceUID fd = psps_io_open_read_candidates(path);
    if (fd < 0) {
        return -1;
    }
    int n = sceIoRead(fd, dst, (SceSize)max_len);
    sceIoClose(fd);
    return (n >= 0) ? (int32_t)n : -1;
#else
    FILE* f = psps_io_open_read_candidates(path);
    if (f == NULL) {
        return -1;
    }
    size_t n = fread(dst, 1u, (size_t)max_len, f);
    fclose(f);
    return (int32_t)n;
#endif
}

void psps_io_shutdown(void) {
    for (int i = 0; i < PSPS_IO_MAX_SLOTS; i++) {
#ifdef __PSP__
        if (g_psps_io_open[i]) {
            sceIoClose(g_psps_io_slots[i]);
            g_psps_io_open[i] = false;
        }
#else
        if (g_psps_io_slots[i] != NULL) {
            fclose(g_psps_io_slots[i]);
            g_psps_io_slots[i] = NULL;
        }
#endif
    }
}

#endif /* PSPS_IO_IMPL_INCLUDED */
#endif /* PSPS_IO_IMPLEMENTATION */
