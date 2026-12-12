; ============================================================================
; VZ300 + DOS BASIC V1.2 — Unified Extension Patch (0x0000-0x5FFF)
;
; Features:
;   - Dynamic Sectors/Track : DPB Byte 127 (0x00 = default 16, else literal 1..24)
;   - Dynamic Tracks/Side   : DPB Byte 124 (0x00 = default 40, else literal 1..83)
;   - Reserved DPB Bytes    : Byte 125 = 0x00 (FM), Byte 126 = 0x00 (128 B/sector)
;   - Stepper Scaling       : 2 phase steps/track <= 50 trk (48 TPI),
;                             1 phase step/track  >= 51 trk (96 TPI)
;   - Bitmap Spillover      : >124 B spills to Track 0 Sec 16 (or Track 1 Sec 0)
;   - Subdirectories        : MKDIR "NAME", CD "NAME", CD "..", CD "/", CD,
;                             and non-empty directory protection in ERA
; ============================================================================

    DEVICE NOSLOT64K

; --- Load Base 24 KB VZ300 ROM (0x0000-0x3FFF BASIC, 0x4000-0x5FFF DOS) ---
    ORG 0x0000
    INCBIN "VZ300.rom"

; --- External Main BASIC & DOS ROM Entry Points (DOS V1.2) ---
L1997       EQU 0x1997      ; ?SYNTAX ERROR
L1E4A       EQU 0x1E4A      ; ?FC ERROR (Illegal function call)
S2B1C       EQU 0x2B1C      ; Evaluate 8-bit integer expression into A
S4241       EQU 0x4241      ; DOS error handler
S4738       EQU 0x4738      ; Zero 128-byte sector buffer at (IY+0x31..32)
L4B0C       EQU 0x4B0C      ; INIT body after DI & motor-on
L4CC7       EQU 0x4CC7      ; INIT post-sector-write latch save & interleave step
L4D67       EQU 0x4D67      ; Stock 16-sector 3:1 interleave table
L530E       EQU 0x530E      ; STATUS free-record & KB print tail
L5367       EQU 0x5367      ; Parse quoted 8-char filename & verify EOL
L5431       EQU 0x5431      ; L53EA hunt-for-0x80-sync entry
L587B       EQU 0x587B      ; Create directory entry & allocate 1st sector
L58BF       EQU 0x58BF      ; Allocate 1 free sector in RAM bitmap
L58F2       EQU 0x58F2      ; L58BF INC (IY+16) track loop
L58FF       EQU 0x58FF      ; L58BF mark found sector allocated
L5913       EQU 0x5913      ; Search current directory for filename
L5976       EQU 0x5976      ; L5968 sector read loop entry
L59A1       EQU 0x59A1      ; Write 128-byte sector buffer to disk
L59CF       EQU 0x59CF      ; Unrolled 8-bit FM byte write loop
L5B27       EQU 0x5B27      ; Read 128-byte sector into buffer
L5B50       EQU 0x5B50      ; L5B27 hunt-for-0x80-sync entry
L5E05       EQU 0x5E05      ; L5B27 130-byte payload read loop
L5EBE       EQU 0x5EBE      ; Millisecond delay loop (BC ms)
L5F01       EQU 0x5F01      ; Step head OUT by B tracks
L5F41       EQU 0x5F41      ; Turn active drive motor & select ON
L5F52       EQU 0x5F52      ; Turn drive motor & stepper coils OFF

; ============================================================================
; SECTION 1: EXACT-WIDTH IN-PLACE CALL-SITE PATCHES
; ============================================================================

    ; --- Expand IY Workspace by 0xA8 (168 B) for 248-Byte RAM Bitmap ---
    ORG 0x404F
    LD DE, 0xFE22           ; Exact 3 B (was 0xFECA)

    ORG 0x406B
    LD DE, 0x01DF           ; Exact 3 B (was 0x0137)

    ; --- Cold-Boot DPB & CWD Initialization ---
    ORG 0x40DE
    CALL S_BOOT_DPB         ; Exact 3 B (was CALL L5F41)

    ; --- Point RST 0x10 Command Hook to Relocated Tables (Adds MKDIR, CD) ---
    ORG 0x42EF
    LD DE, T_DOS_KW - 1     ; Exact 3 B (was 0x432D)

    ORG 0x431F
    LD HL, T_DOS_JT         ; Exact 3 B (was 0x4371)

    ; --- LOAD/BLOAD/BRUN/RUN (43B1..43BC, 12 B): Motor On + Probe DPB ---
    ORG 0x43B1
    CALL S_MTR_PROBE
    DS 9, 0x00

    ; --- SAVE: Read Bitmap (448C..44AB, 32 B) ---
    ORG 0x448C
    CALL S_RD_BM
    DS 29, 0x00

    ; --- SAVE: Free Sector Index Using (IY+16, IY+15) (4541..4551, 17 B) ---
    ORG 0x4541
    CALL S_BM_IDX_16
    DS 14, 0x00

    ; --- SAVE: Write Bitmap (459D..45C5, 41 B; preserves 45C6: PUSH AF) ---
    ORG 0x459D
    CALL S_WR_BM
    DS 38, 0x00

    ; --- OPEN (4632..463D, 12 B): Motor On + Probe DPB ---
    ORG 0x4632
    CALL S_MTR_PROBE
    DS 9, 0x00

    ; --- Redirect Bitmap Read/Write Helpers ---
    ORG 0x4717
    JP S_RD_BM

    ORG 0x4754
    JP S_WR_BM

    ; --- CLOSE (4818..482B, 20 B): Motor On + Write-Protect Check ---
    ORG 0x4818
    CALL S_MTR_WP
    DS 17, 0x00

    ; --- DIR: Probe DPB + Set CWD (4913..491A, 8 B) ---
    ORG 0x4913
    CALL S_PROBE_DIR
    DS 5, 0x00

    ; --- DIR: Load Buffer Ptr, DE=6, C=8/7 (4923..492D, 11 B; preserves 492E) ---
    ORG 0x4923
    CALL S_DIR_SETUP
    DS 8, 0x00

    ; --- DIR: Advance Sector / Subdir Chain (4985..498C, 8 B) ---
    ORG 0x4985
    CALL S_NEXT_DIR
    DS 5, 0x00

    ; --- ERA: Motor On + WP Check + Probe DPB (499C..49AF, 20 B) ---
    ORG 0x499C
    CALL S_MTR_WP_P
    DS 17, 0x00

    ; --- ERA: Empty-Subdirectory Guard (49C0..49C8, 9 B) ---
    ORG 0x49C0
    CALL S_ERA_CHK
    DS 6, 0x00

    ; --- ERA: Read Bitmap (49D7..49F6, 32 B) ---
    ORG 0x49D7
    CALL S_RD_BM
    DS 29, 0x00

    ; --- ERA: Free Sector Index Using (IY+12, IY+11) (4A27..4A37, 17 B) ---
    ORG 0x4A27
    CALL S_BM_IDX_12
    DS 14, 0x00

    ; --- ERA: Write Bitmap (4A4F..4A7A, 44 B) ---
    ORG 0x4A4F
    CALL S_WR_BM
    DS 41, 0x00

    ; --- REN: Motor On + WP Check + Probe DPB (4A98..4AAB, 20 B) ---
    ORG 0x4A98
    CALL S_MTR_WP_P
    DS 17, 0x00

    ; --- INIT: Argument Parser (4B08..4B0B, 4 B) ---
    ORG 0x4B08
    JP S_INIT_ENTRY
    NOP

    ; --- INIT: Interleave Table Selectors (4B81..4B84 & 4D10..4D13, 4 B each) ---
    ORG 0x4B81
    CALL S_GET_INT
    NOP

    ORG 0x4D10
    CALL S_GET_INT
    NOP

    ; --- INIT: Format Track Limit Check (4CE2..4CE6, 5 B) ---
    ORG 0x4CE2
    CP (IY+0x3B)
    JR Z, 0x4CF9

    ; --- INIT: Park Head Before Verify Pass (4D03..4D07, 5 B) ---
    ORG 0x4D03
    CALL S_PARK_HEAD
    NOP
    NOP

    ; --- INIT: Verify Track Increment & Limit Check (4D29..4D33, 11 B) ---
    ORG 0x4D29
    INC (IY+0x12)
    LD A, (IY+0x12)
    CP (IY+0x3B)
    JR Z, 0x4D3B

    ; --- INIT: Write DPB + Initial Bitmap & Park Head (4D3B..4D3F, 5 B) ---
    ORG 0x4D3B
    CALL S_INIT_BM
    NOP
    NOP

    ; --- DRIVE: Reset CWD to Root on Drive Select (4D84..4D87, 4 B) ---
    ORG 0x4D84
    JP S_DRIVE_RST
    NOP

    ; --- IN# (4E41..4E4C, 12 B): Motor Spin-Up ---
    ORG 0x4E41
    CALL S_MTR_50MS
    DS 9, 0x00

    ; --- PR# (4F24..4F37, 20 B): Motor On + Write-Protect Check ---
    ORG 0x4F24
    CALL S_MTR_WP
    DS 17, 0x00

    ; --- DCOPY: Dynamic Track Size & Source DPB Probe ---
    ORG 0x5068
    CALL S_DCOPY_CHK        ; 5068..506D (6 B)
    DS 3, 0x00

    ORG 0x508E
    CALL S_DCOPY_PROBE      ; 508E..5090 (3 B)

    ; --- DCOPY Read Loop Sector/Track Increment (50AB..50C2, 24 B) ---
    ORG 0x50AB
    CALL S_DCOPY_NEXT
    JR C, 0x5091
    JR Z, 0x50CB
    DS 17, 0x00

    ; --- DCOPY Write Pass Motor + WP Check (50D7..50EA, 20 B) ---
    ORG 0x50D7
    CALL S_MTR_WP
    DS 17, 0x00

    ; --- DCOPY Write Loop Sector/Track Increment (5108..511F, 24 B) ---
    ORG 0x5108
    CALL S_DCOPY_NEXT
    JR C, 0x50F1
    JR Z, 0x5137
    DS 17, 0x00

    ; --- STATUS: Read 1/2-Sector Bitmap & Count Free Bits ---
    ORG 0x52E2
    CALL S_RD_BM            ; 52E2..52F0 (15 B)
    DS 12, 0x00

    ORG 0x52F4
    JP S_STATUS_CNT         ; 52F4..530D (26 B; preserves 530E: LD L, E)
    DS 23, 0x00

    ; --- L53EA: Header Retries & Track-Mismatch Recalibration ---
    ORG 0x53EA
    CALL S_HDR_RETRY        ; 53EA..53ED (4 B)
    NOP

    ORG 0x53F6
    CALL S_RECAL            ; 53F6..53FA (5 B)
    NOP
    NOP

    ; --- L58BF: Sector Allocator (Preserves 58EC: JR NZ, 0x58E0) ---
    ORG 0x58EE
    JP L_ALLOC3             ; 58EE..58F1 (4 B)
    NOP

    ORG 0x58F8
    JP L_CHK_MAXTRK         ; 58F8..58FE (7 B)
    DS 4, 0x00

    ; --- L5913 (Directory Search): Init CWD, Setup 8/7 & Advance ---
    ORG 0x5913
    CALL S_DIR_INIT         ; 5913..5920 (14 B)
    DS 11, 0x00

    ORG 0x5928
    CALL S_5913_SETUP       ; 5928..5933 (12 B; preserves 5934)
    DS 9, 0x00

    ORG 0x595B
    CALL S_NEXT_DIR         ; 595B..5962 (8 B)
    DS 5, 0x00

    ; --- L5968 (Free Slot Search): Init CWD, Setup 8/7 & Grow Subdir ---
    ORG 0x5968
    CALL S_DIR_INIT         ; 5968..5975 (14 B)
    DS 11, 0x00

    ORG 0x597D
    CALL S_5968_SETUP       ; 597D..5984 (8 B; preserves 5985)
    DS 5, 0x00

    ORG 0x5994
    CALL S_NEXT_DIR         ; 5994..59A0 (13 B)
    JR NZ, L5976
    JP S_GROW_SUBDIR
    DS 5, 0x00

    ; --- Stepper Clamping & 48/96 TPI Multiplier ---
    ORG 0x5ED2
    CALL S_STEP_CLAMP       ; 5ED2..5ED7 (6 B)
    DS 3, 0x00

    ORG 0x5ED8
    CALL S_STEP_MUL         ; 5ED8..5EDC (5 B)
    NOP
    NOP

    ORG 0x5F09
    CALL S_STEP_MUL         ; 5F09..5F0D (5 B)
    NOP
    NOP

; ============================================================================
; SECTION 2: RECLAIMED POCKET ROUTINES (STRICTLY WITHIN 0x4000-0x5FFF)
; ============================================================================

; ----------------------------------------------------------------------------
; POCKET 1 (0x432E-0x4390, 99 B): MKDIR, CD & Subdir Parent-Link Init
; ----------------------------------------------------------------------------
    ORG 0x432E

S_MKDIR:
    CALL L5367              ; Parse quoted 8-char name into IY+01..08 & check EOL
    OR A
    JP NZ, S4241
    PUSH HL                 ; Save BASIC text pointer
    CALL S_MTR_WP           ; DI, motor on, 50 ms spin-up, check write-protect
    CALL S_RD_BM            ; Refresh DPB & load bitmap into RAM
    LD (IY+0x09), 0x53      ; Directory entry type = 'S' (Subdirectory)
    CALL L587B              ; Create 'S' entry in CWD & allocate 1st subdir sector
    OR A
    JP NZ, S4241
    LD A, (IY+0x16)         ; Allocated subdirectory Track
    LD (IY+0x12), A
    LD A, (IY+0x15)         ; Allocated subdirectory Sector
    LD (IY+0x11), A
    CALL S_INIT_SUBDIR      ; Zero 128B buffer, store parent at +0x7C..7D, write sector
    CALL S_WR_BM            ; Write updated allocation bitmap to disk
    CALL L5F52              ; Turn drive motor off
    EI
    POP HL
    RET

S_CD:
    DEC HL
    RST 0x10
    JP Z, L_CD_ROOT         ; Bare 'CD' -> return to root
    CALL L5367
    OR A
    JP NZ, S4241
    JP L_CD_DISPATCH        ; Handle "/", "..", or subdirectory lookup

S_INIT_SUBDIR:
    CALL S4738              ; Zero 128-byte sector buffer at (IY+0x31..32)
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD DE, 0x007C           ; Bytes 0x7C..0x7D hold (ParentTrack, ParentSector)
    ADD HL, DE
    LD A, (IY+0x3F)         ; Current CWD Track = Parent Track
    LD (HL), A
    INC HL
    LD A, (IY+0x40)         ; Current CWD Sector = Parent Sector
    LD (HL), A
    JP 0x474C               ; Write sector via L4749 tail (CALL L59A1 / err check / RET)

    ASSERT $ <= 0x4391

; ----------------------------------------------------------------------------
; POCKET 2 (0x471A-0x4737, 30 B) & POCKET 3 (0x4757-0x4777, 33 B): INIT Parser
; Syntax: INIT [tracks][,sectors]
; ----------------------------------------------------------------------------
    ORG 0x471A

S_INIT_ENTRY:
    CALL S_INIT_DPB         ; Reset DPB defaults (40 trk, 16 sec, root) without motor-on
    DEC HL
    RST 0x10
    JR Z, L_INIT_GO         ; Bare 'INIT'
    CP 0x2C                 ; Leading comma ('INIT ,18')?
    JR Z, .to_arg2
    CALL S2B1C              ; 1st arg: Tracks per side (1..83)
    LD B, 0x54
    CALL S_CHK_RNG
    LD (IY+0x3B), A
    JR Z, L_INIT_GO
.to_arg2:
    JP S_INIT_ARG2

    ASSERT $ <= 0x4738

    ORG 0x4757

S_INIT_ARG2:
    LD A, (HL)              ; Fetch delimiter after optional Tracks arg
    CP 0x2C                 ; Require ',' before Sectors per track
    JP NZ, L1997
    RST 0x10
    CALL S2B1C              ; 2nd arg: Sectors per track (1..24)
    LD B, 0x19
    CALL S_CHK_RNG
    LD (IY+0x3A), A
    JR Z, L_INIT_GO
    JP L1997
L_INIT_GO:
    DI
    CALL L5F41              ; Turn active drive motor & select ON
    JP L4B0C                ; Enter stock INIT body after motor-on

    ASSERT $ <= 0x4778

; ----------------------------------------------------------------------------
; POCKET 4 (0x4B90-0x4CC6, 311 B): Reclaimed INIT FM-Loop Space
; ----------------------------------------------------------------------------
    ORG 0x4B90

L4B90_TRAMP:
    CALL L59CF              ; Shared unrolled FM write loop
    RES 6, D                ; Re-assert Write Gate for next sector on track
    JP L4CC7

T_DOS_KW:
    DB 0xCC, "OAD"          ;  0: LOAD
    DB 0xD3, "AVE"          ;  1: SAVE
    DB 0xCF, "PEN"          ;  2: OPEN
    DB 0xC3, "LOSE"         ;  3: CLOSE
    DB 0xC2, "SAVE"         ;  4: BSAVE
    DB 0xC2, "LOAD"         ;  5: BLOAD
    DB 0xC2, "RUN"          ;  6: BRUN
    DB 0xC4, "IR"           ;  7: DIR
    DB 0xC5, "RA"           ;  8: ERA
    DB 0xD2, "EN"           ;  9: REN
    DB 0xC9, "NIT"          ; 10: INIT
    DB 0xC4, "RIVE"         ; 11: DRIVE
    DB 0xC9, "N#"           ; 12: IN#
    DB 0xD0, "R#"           ; 13: PR#
    DB 0xC4, "COPY"         ; 14: DCOPY
    DB 0xD3, "TATUS"        ; 15: STATUS
    DB 0xCD, "KDIR"         ; 16: MKDIR
    DB 0xC3, "D"            ; 17: CD
    DB 0x80

T_DOS_JT:
    DW 0x4391               ;  0: LOAD
    DW 0x444E               ;  1: SAVE
    DW 0x45F5               ;  2: OPEN
    DW 0x47DD               ;  3: CLOSE
    DW 0x4839               ;  4: BSAVE
    DW 0x48C4               ;  5: BLOAD
    DW 0x48EF               ;  6: BRUN
    DW 0x4906               ;  7: DIR
    DW 0x4994               ;  8: ERA
    DW 0x4A80               ;  9: REN
    DW S_INIT_ENTRY         ; 10: INIT
    DW 0x4D78               ; 11: DRIVE
    DW 0x4D92               ; 12: IN#
    DW 0x4E64               ; 13: PR#
    DW 0x4FFB               ; 14: DCOPY
    DW 0x52D5               ; 15: STATUS
    DW S_MKDIR              ; 16: MKDIR
    DW S_CD                 ; 17: CD

; --- S_BM_LEN: Total Bitmap Bytes in BC; Carry=1 if > 124 (0x7C) ---
S_BM_LEN:
    LD L, (IY+0x3B)
    DEC L
    LD H, 0x00
    LD C, L
    LD B, H
    ADD HL, HL
    LD A, (IY+0x3A)
    CP 0x11
    JR C, .len_ok
    ADD HL, BC
.len_ok:
    LD C, L
    LD B, H
    LD DE, 0x007D
    OR A
    SBC HL, DE
    CCF
    RET

; --- S_BM_SEC2: Select 2nd Bitmap Sector (Track 0 Sec 16 vs Track 1 Sec 0) ---
S_BM_SEC2:
    LD A, (IY+0x3A)
    CP 0x11
    JR C, .sec2_trk1
    LD (IY+0x12), 0x00
    LD (IY+0x11), 0x10
    RET
.sec2_trk1:
    LD (IY+0x12), 0x01
    LD (IY+0x11), 0x00
    RET

; --- S_DCOPY_CHK: Divide Free RAM (HL) by (SPT * 128) Bytes/Track ---
S_DCOPY_CHK:
    LD A, (IY+0x3A)
    SRL A
    LD D, A
    LD E, 0x00
    XOR A
.dc_div:
    SBC HL, DE
    JR C, .dc_done
    INC A
    JR .dc_div
.dc_done:
    LD H, A
    RET

; --- S_DIR_INIT: Set Directory Cursor to CWD (Does NOT Touch RAM Bitmap) ---
S_DIR_INIT:
    LD A, (IY+0x3F)
    LD (IY+0x12), A
    LD A, (IY+0x40)
    LD (IY+0x11), A
    RET

; --- S_NEXT_DIR: Advance Root (Track 0 Sec 0..14) or Subdirectory Chain ---
S_NEXT_DIR:
    LD A, (IY+0x3F)
    OR A
    JR NZ, .nd_sub
    INC (IY+0x11)
    LD A, (IY+0x11)
    CP 0x0F
    RET
.nd_sub:
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD DE, 0x007E
    ADD HL, DE
    LD A, (HL)
    OR A
    RET Z
    LD (IY+0x12), A
    INC HL
    LD A, (HL)
    LD (IY+0x11), A
    OR 0x01
    RET

; --- S_MTR_50MS & S_MTR_WP: Motor Spin-Up & Write-Protect Helpers ---
S_MTR_50MS:
    DI
    CALL L5F41
    PUSH BC
    LD BC, 0x0032
    CALL L5EBE
    POP BC
    RET

S_MTR_WP:
    CALL S_MTR_50MS
    IN A, (0x13)
    OR A
    LD A, 0x04
    JP M, S4241
    RET

; --- S_STATUS_CNT: Count Free Sector Bits Across Active Bitmap ---
S_STATUS_CNT:
    CALL S_BM_LEN
    LD L, (IY+0x34)
    LD H, (IY+0x35)
    LD DE, 0x0000
.st_byte:
    PUSH BC
    LD B, 0x08
    LD A, (HL)
.st_bit:
    RRC A
    JR C, .st_used
    INC DE
.st_used:
    DJNZ .st_bit
    INC HL
    POP BC
    DEC BC
    LD A, B
    OR C
    JR NZ, .st_byte
    JP L530E

    ASSERT $ <= 0x4CC7

; ----------------------------------------------------------------------------
; POCKET 5 (0x54CE-0x56DE, 529 B): Deduplicate L53EA Sync, Bitmap & Init Aux
; ----------------------------------------------------------------------------
    ORG 0x54CE

    CALL S_FM_IN
    CP 0xFE
    JP NZ, L5431
    CALL S_FM_IN
    CP 0xE7
    JP NZ, L5431
    CALL S_FM_IN
    CP 0x18
    JP NZ, L5431
    CALL S_FM_IN
    CP 0xC3
    JP NZ, L5431
    JP 0x56DF

S_FM_IN:
    REPT 7
        LD A, 0x00
        IN A, (0x11)
        IN A, (C)
        JP P, $-2
        DEC HL
        INC HL
        DEC HL
        INC HL
        DEC HL
        INC HL
        NOP
    ENDR
    LD A, 0x00
    IN A, (0x11)
    LD B, A
    IN A, (C)
    JP P, $-2
    LD A, B
    RET

; --- S_PROBE_DPB: Read Track 0 Sec 15 & Cache DPB Bytes 124..127 Only ---
S_PROBE_DPB:
    LD (IY+0x12), 0x00
    LD (IY+0x11), 0x0F
    CALL L5B27
    OR A
    JP NZ, S4241
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD DE, 0x007C
    ADD HL, DE              ; HL = sector buffer + 124 (Byte 124)
    LD A, (HL)              ; Byte 124: Tracks per side (0x00 -> default 40)
    OR A
    JR NZ, .pr_trk_ok
    LD A, 0x28
.pr_trk_ok:
    LD (IY+0x3B), A
    INC HL                  ; Byte 125: Encoding (reserved)
    LD A, (HL)
    LD (IY+0x3D), A
    INC HL                  ; Byte 126: Bytes per sector (reserved)
    LD A, (HL)
    LD (IY+0x3C), A
    INC HL                  ; Byte 127: Sectors per track (0x00 -> default 16)
    LD A, (HL)
    OR A
    JR NZ, .pr_sec_ok
    LD A, 0x10
.pr_sec_ok:
    LD (IY+0x3A), A
    XOR A
    RET

; --- S_RD_BM: Probe DPB & Load 1- or 2-Sector Bitmap into (IY+34..35) ---
S_RD_BM:
    CALL S_PROBE_DPB
    LD E, (IY+0x34)
    LD D, (IY+0x35)
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD BC, 0x007C
    LDIR
    CALL S_BM_LEN
    JR NC, .rd_done
    CALL S_BM_SEC2
    CALL L5B27
    OR A
    JP NZ, S4241
    LD HL, 0x007C
    LD E, (IY+0x34)
    LD D, (IY+0x35)
    ADD HL, DE
    EX DE, HL
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD BC, 0x007C
    LDIR
.rd_done:
    XOR A
    RET

; --- S_WR_BM: Write 1- or 2-Sector Bitmap & Encode DPB Bytes 124..127 ---
S_WR_BM:
    CALL S4738
    LD (IY+0x12), 0x00
    LD (IY+0x11), 0x0F
    LD E, (IY+0x31)
    LD D, (IY+0x32)
    LD L, (IY+0x34)
    LD H, (IY+0x35)
    LD BC, 0x007C
    LDIR
    LD A, (IY+0x3B)         ; Byte 124: Tracks per side
    LD (DE), A
    INC DE
    LD A, (IY+0x3D)         ; Byte 125: Encoding
    LD (DE), A
    INC DE
    LD A, (IY+0x3C)         ; Byte 126: Bytes per sector
    LD (DE), A
    INC DE
    LD A, (IY+0x3A)         ; Byte 127: Sectors per track
    LD (DE), A
    CALL L59A1
    OR A
    JP NZ, S4241
    CALL S_BM_LEN
    JR NC, .wr_done
    CALL S_BM_SEC2
    CALL S4738
    LD HL, 0x007C
    LD E, (IY+0x34)
    LD D, (IY+0x35)
    ADD HL, DE
    LD E, (IY+0x31)
    LD D, (IY+0x32)
    LD BC, 0x007C
    LDIR
    CALL L59A1
    OR A
    JP NZ, S4241
.wr_done:
    XOR A
    RET

; --- S_INIT_BM: Initialize RAM Bitmap, Write DPB & Park Head ---
S_INIT_BM:
    LD L, (IY+0x34)
    LD H, (IY+0x35)
    LD (HL), 0x00
    LD E, L
    LD D, H
    INC DE
    LD BC, 0x00F7
    LDIR
    LD A, (IY+0x3A)
    CP 0x11
    JR C, .ibm_spill
    SUB 0x10
    LD B, A
    LD A, 0xFF
.ibm_mask:
    SLA A
    DJNZ .ibm_mask
    LD C, A
    LD L, (IY+0x34)
    LD H, (IY+0x35)
    LD B, (IY+0x3B)
    DEC B
.ibm_fill:
    INC HL
    INC HL
    LD (HL), C
    INC HL
    DJNZ .ibm_fill
.ibm_spill:
    CALL S_BM_LEN
    JR NC, .ibm_write
    LD A, (IY+0x3A)
    CP 0x11
    JR NC, .ibm_write
    LD L, (IY+0x34)
    LD H, (IY+0x35)
    SET 0, (HL)
.ibm_write:
    CALL S_WR_BM
S_PARK_HEAD:
    LD A, (IY+0x3B)
    DEC A
    LD B, A
    JP L5F01

S_RECAL:
    LD B, (IY+0x3B)
    JP L5F01

S_DRIVE_RST:
    LD C, A                 ; Preserve drive # (1 or 2) in C for DCOPY callers
    XOR A
    LD (IY+0x3F), A
    LD (IY+0x40), A
    LD A, C
    CP 0x01
    JP NZ, 0x4D8D
    JP 0x4D88

S_CHK_RNG:
    PUSH AF                 ; Preserve Z flag from S2B1C
    OR A
    JP Z, L1E4A
    CP B
    JP NC, L1E4A
    POP AF
    RET

S_INIT_DPB:
    LD (IY+0x3A), 0x10
    LD (IY+0x3B), 0x28
    XOR A
    LD (IY+0x3C), A
    LD (IY+0x3D), A
    LD (IY+0x3F), A
    LD (IY+0x40), A
    RET

S_BOOT_DPB:
    CALL S_INIT_DPB
    JP L5F41

    ASSERT $ <= 0x56DF

; ----------------------------------------------------------------------------
; POCKET 6 (0x5BEA-0x5DFD, 532 B): Deduplicate L5B27 Sync, Subdir & CD Logic
; ----------------------------------------------------------------------------
    ORG 0x5BEA

    CALL S_FM_IN
    CP 0xC3
    JP NZ, L5B50
    CALL S_FM_IN
    CP 0x18
    JP NZ, L5B27
    CALL S_FM_IN
    CP 0xE7
    JP NZ, L5B27
    CALL S_FM_IN
    CP 0xFE
    JP NZ, L5B27
    JP L5E05

; --- S_GROW_SUBDIR: Allocate & Chain New Sector When Subdirectory Fills ---
S_GROW_SUBDIR:
    LD A, (IY+0x3F)
    OR A
    LD A, 0x03              ; Root capped at 120 files (?DIRECTORY FULL)
    RET Z
    LD E, (IY+0x11)
    LD D, (IY+0x12)
    PUSH DE
    CALL S_RD_BM
    CALL L58BF
    OR A
    JR Z, .gs_ok
    POP DE
    RET
.gs_ok:
    CALL S_WR_BM
    POP DE
    LD (IY+0x11), E
    LD (IY+0x12), D
    CALL L5B27
    OR A
    RET NZ
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD DE, 0x007E
    ADD HL, DE
    LD A, (IY+0x16)
    LD (HL), A
    INC HL
    LD A, (IY+0x15)
    LD (HL), A
    CALL L59A1
    OR A
    RET NZ
    LD A, (IY+0x16)
    LD (IY+0x12), A
    LD A, (IY+0x15)
    LD (IY+0x11), A
    CALL S4738
    CALL L59A1
    OR A
    RET NZ
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    XOR A
    RET

; --- S_ERA_CHK: Prevent Deleting Non-Empty Subdirectory ('S') ---
S_ERA_CHK:
    LD A, (DE)
    INC DE
    LD (IY+0x16), A
    LD A, (DE)
    LD (IY+0x15), A
    LD A, (IY+0x0A)
    CP 0x53
    RET NZ
    PUSH DE
    LD E, (IY+0x11)
    LD D, (IY+0x12)
    PUSH DE
    LD A, (IY+0x16)
    LD (IY+0x12), A
    LD A, (IY+0x15)
    LD (IY+0x11), A
.ec_sec:
    CALL L5B27
    OR A
    JP NZ, S4241
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD B, 0x07
.ec_ent:
    LD A, (HL)
    CP 0x02
    JR NC, .ec_not_empty
    LD DE, 0x0010
    ADD HL, DE
    DJNZ .ec_ent
    LD DE, 0x000E
    ADD HL, DE
    LD A, (HL)
    OR A
    JR Z, .ec_ok
    LD (IY+0x12), A
    INC HL
    LD A, (HL)
    LD (IY+0x11), A
    JR .ec_sec
.ec_not_empty:
    POP DE
    POP DE
    LD A, 0x10              ; ?ILLEGAL WRITE (directory not empty)
    JP S4241
.ec_ok:
    POP DE
    LD (IY+0x11), E
    LD (IY+0x12), D
    CALL L5B27
    OR A
    JP NZ, S4241
    POP DE
    RET

; --- L_CD_ROOT & L_CD_DISPATCH: Handle CD, CD "/", CD "..", and CD "NAME" ---
L_CD_ROOT:
    XOR A
    LD (IY+0x3F), A         ; CWD Track = 0 (Root)
    LD (IY+0x40), A         ; CWD Sector = 0 (Root)
    RET

L_CD_DISPATCH:
    LD A, (IY+0x01)
    CP 0x2F                 ; '/' ?
    JR NZ, .chk_dotdot
    LD A, (IY+0x02)
    CP 0x20                 ; Exact "/" ?
    JR Z, L_CD_ROOT
    JR .cd_find
.chk_dotdot:
    CP 0x2E                 ; First '.' ?
    JR NZ, .cd_find
    LD A, (IY+0x02)
    CP 0x2E                 ; Second '.' ?
    JR NZ, .cd_find
    LD A, (IY+0x03)
    CP 0x20                 ; Exact ".." (3rd char is space)?
    JR NZ, .cd_find
    LD A, (IY+0x3F)         ; Already in Root (Track 0)?
    OR A
    RET Z                   ; Already at root -> done
    PUSH HL                 ; Save BASIC text pointer
    CALL S_MTR_PROBE        ; DI, motor on, 50 ms spin-up, probe DPB
    CALL S_DIR_INIT         ; Target = current subdir's 1st sector (IY+3F, IY+40)
    CALL L5B27              ; Read 1st sector of current subdir into buffer
    OR A
    JP NZ, S4241
    LD L, (IY+0x31)         ; Read (ParentTrack, ParentSector) at buffer + 0x7C..7D
    LD H, (IY+0x32)
    LD DE, 0x007C
    ADD HL, DE
    LD A, (HL)              ; Parent Track (0x00 = Root)
    LD (IY+0x3F), A
    INC HL
    LD A, (HL)              ; Parent Sector (0x00 = Root)
    LD (IY+0x40), A
    JR L_CD_EXIT
.cd_find:
    PUSH HL
    CALL S_MTR_PROBE
    CALL L5913
L_CD_CONT:
    CP 0x02
    JR Z, .cd_chk_type
    OR A
    JR NZ, .cd_err
    LD A, 0x0D
.cd_err:
    JP S4241
.cd_chk_type:
    LD A, (IY+0x0A)
    CP 0x53
    LD A, 0x0C
    JP NZ, S4241
    LD A, (DE)
    LD (IY+0x3F), A
    INC DE
    LD A, (DE)
    LD (IY+0x40), A
L_CD_EXIT:
    CALL L5F52
    EI
    POP HL
    RET

; --- Directory Setup, Motor & DCOPY Helpers ---
S_DIR_SETUP:
    CALL S_5968_SETUP
    LD C, B
    LD DE, 0x0006
    RET

S_5913_SETUP:
    PUSH IY
    POP DE
    INC DE
S_5968_SETUP:
    LD L, (IY+0x31)
    LD H, (IY+0x32)
    LD B, 0x08
    LD A, (IY+0x3F)
    OR A
    RET Z
    LD B, 0x07
    RET

S_MTR_PROBE:
    CALL S_MTR_50MS
    JP S_PROBE_DPB

S_MTR_WP_P:
    CALL S_MTR_WP
    JP S_PROBE_DPB

S_PROBE_DIR:
    CALL S_PROBE_DPB
    JP S_DIR_INIT

S_DCOPY_PROBE:
    CALL L5F41
    LD A, (IY+0x12)
    OR A
    RET NZ
    CALL S_PROBE_DPB
    LD HL, 0xFFC8
    ADD HL, SP
    LD DE, 0x7AE9
    OR A
    SBC HL, DE
    CALL S_DCOPY_CHK
    LD (IY+0x36), H
    LD (IY+0x12), 0x00
    LD (IY+0x11), 0x00
    RET

S_DCOPY_NEXT:
    INC (IY+0x11)
    LD A, (IY+0x11)
    CP (IY+0x3A)
    RET C
    LD (IY+0x11), 0x00
    INC (IY+0x12)
    LD A, (IY+0x12)
    CP (IY+0x3B)
    RET Z
    OR A
    RET

    ASSERT $ <= 0x5DFE

; ----------------------------------------------------------------------------
; POCKET 7 (0x5F5F-0x5FFF, 161 B): End-of-ROM High-Frequency Helpers
; ----------------------------------------------------------------------------
    ORG 0x5F5F

T_INT18:
    DB 0x00, 0x0B, 0x04, 0x0F, 0x08, 0x01, 0x0C, 0x05, 0x10
    DB 0x09, 0x02, 0x0D, 0x06, 0x11, 0x0A, 0x03, 0x0E, 0x07, 0xFF

S_STEP_MUL:
    LD (IY+0x14), A
    LD A, (IY+0x3B)
    CP 0x33
    RET NC
    SLA B
    RET

S_STEP_CLAMP:
    LD A, (IY+0x14)
    ADD A, B
    CP (IY+0x3B)
    RET C
    LD A, (IY+0x3B)
    DEC A
    RET

S_HDR_RETRY:
    LD A, (IY+0x3A)
    ADD A, A
    LD H, A
    ADD A, A
    ADD A, A
    ADD A, H
    LD H, A
    LD L, 0x0A
    RET

S_GET_INT:
    LD IX, L4D67
    LD A, (IY+0x3A)
    CP 0x11
    RET C
    LD IX, T_INT18
    RET

L_ALLOC3:
    LD A, (IY+0x3A)
    CP 0x11
    JR C, .a3_next_trk
    INC HL
    LD C, (HL)
.a3_bit:
    RRC C
    JP NC, L58FF
    INC (IY+0x15)
    LD A, (IY+0x15)
    CP (IY+0x3A)
    JR NZ, .a3_bit
.a3_next_trk:
    LD (IY+0x15), 0x00
    JP L58F2

L_CHK_MAXTRK:
    CP (IY+0x3B)
    JP NZ, 0x58CE
    LD A, 0x07
    RET

S_BM_IDX_16:
    LD A, (IY+0x16)
    LD C, (IY+0x15)
    JR L_BM_CORE
S_BM_IDX_12:
    LD A, (IY+0x12)
    LD C, (IY+0x11)
L_BM_CORE:
    DEC A
    LD E, A
    LD D, 0x00
    PUSH BC
    LD C, E
    LD B, D
    EX DE, HL
    ADD HL, HL
    LD A, (IY+0x3A)
    CP 0x11
    JR C, .idx_add
    ADD HL, BC
.idx_add:
    ADD HL, DE
    POP BC
    LD A, C
    CP 0x08
    RET C
    INC HL
    CP 0x10
    RET C
    INC HL
    RET

    ASSERT $ <= 0x6000

; --- Export Both 24 KB Combined VZ300 ROM and 8 KB DOS Slice ---
    SAVEBIN "VZ300_PaulDos.rom", 0x0000, 0x6000
    SAVEBIN "vzdos12_ext.rom", 0x4000, 0x2000