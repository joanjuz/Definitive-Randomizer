// SPDX-License-Identifier: GPL-3.0-only
// Several Rare Candies at once in Pokémon X and Y (their DllBag.cro is the same file).
//
// The routine lives in the zero padding after the code of DllBag.cro: nothing of code.bin is written, whose free room belongs to Player Level
// Caps. Each hook replaces one instruction by a branch, so every address below is an offset of DllBag.cro and the load address does not matter.
//
// «Use» opens the quantity window of the Bag; once confirmed, the game's own flow runs once per candy: level, stats, moves of that level. The
// evolution is checked after the last one. It stops when the item cannot be used any more (level 100 or a level cap).
//
// State: 8 bytes in the unused tail of the last .bss page. +0 candies still to use, +4 phase (0 idle, 1 window open, 2 next candy).
.org 0
// 0x6AB0, result of the quantity window. Replaces «cmp r0, #0xb»; r4 = Bag data, r5 = Use object.
window:
    ldr r3, state
    ldr r2, [r3, #4]
    cmp r2, #1
    bne window_original
    cmp r0, #1
    cmpne r0, #2
    beq confirmed
    cmp r0, #3
    cmpne r0, #4
    bne window_original
    mov r2, #0
    str r2, [r3]
    str r2, [r3, #4]
window_original:
    cmp r0, #0xb
    b 0x6ab4
confirmed:
    ldr r1, [r4, #0x50]
    sub r1, r1, #1
    str r1, [r3]
    mov r1, #2
    str r1, [r3, #4]
    ldr r0, [r4]
    mov r1, #0
    mov r2, #0
    bl 0xa12c
    mov r1, #4
    strh r1, [r4, #0xc4]
    mov r0, r5
    pop {r3, r4, r5, lr}
    b 0x2b00

// 0x2B00, start of «Use». Replaces «push {r4-r9, lr}».
use:
    ldr r1, [r0, #0x4c]
    ldr r3, state
    ldr r2, [r3, #4]
    cmp r2, #2
    beq use_next
    ldrh r2, [r1, #0x4c]
    cmp r2, #0x32
    bne use_single
    ldrh r2, [r1, #0x4e]
    cmp r2, #1
    bls use_single
    push {r3, lr}
    mov r2, #1
    str r2, [r1, #0x50]
    ldr r0, [r1]
    mov r1, #1
    bl 0xa12c
    pop {r3, lr}
    mov r2, #1
    str r2, [r3, #4]
    mov r0, #0x15
    bx lr
use_single:
    mov r2, #0
    str r2, [r3]
use_next:
    mov r2, #0
    str r2, [r3, #4]
    push {r4, r5, r6, r7, r8, r9, lr}
    b 0x2b04

// 0x370C, one candy finished: its moves are learned and the evolution is about to be checked. Replaces «ldr r0, [r4, #0x130]».
finished:
    ldr r3, state
    ldr r0, [r3]
    cmp r0, #0
    beq finished_original
    ldrh r1, [r4, #0x4c]
    cmp r1, #0x32
    bne finished_clear
    ldr r0, [r4, #0x58]
    ldrh r2, [r4, #0xc4]
    ldr r3, [r5, #0x54]
    bl 0x428
    cmp r0, #0
    beq finished_clear
    ldr r0, [r5, #8]
    ldr r0, [r0, #0x30]
    mov r1, #0x32
    mov r2, #1
    ldr r3, [r5, #0x54]
    bl 0x500
    ldr r3, state
    ldr r0, [r3]
    sub r0, r0, #1
    str r0, [r3]
    mov r0, #2
    str r0, [r3, #4]
    mov r0, #4
    strh r0, [r4, #0xc4]
    mov r0, r5
    add sp, sp, #0xc
    pop {r4, r5, r6, r7, r8, r9, lr}
    b 0x2b00
finished_clear:
    ldr r3, state
    mov r0, #0
    str r0, [r3]
    str r0, [r3, #4]
finished_original:
    ldr r0, [r4, #0x130]
    b 0x3710

state: .word 0x660ff0
