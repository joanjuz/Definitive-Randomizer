// SPDX-License-Identifier: GPL-3.0-only
// Experimental XY only. Addresses are supplied by the independent title profile.
// All hooks preserve live registers; wrappers deliberately return comparison flags.
marker:
.word 0x434C5958
.word 1
compare_r0:
push {r0, r1, r2, lr}
bl resolve_cap
mov r1, r0
ldr r0, [sp]
cmp r0, r1
pop {r0, r1, r2, pc}
compare_r9:
push {r0, lr}
bl resolve_cap
cmp r9, r0
pop {r0, pc}
clamp_increment:
push {r0, r1, r2, r3, r12, lr}
bl resolve_cap
ldr r1, [sp]
cmp r1, r0
movhs r5, r1
bhs clamp_end
cmp r5, r0
movhi r5, r0
clamp_end:
pop {r0, r1, r2, r3, r12, pc}
resolve_cap:
push {r1, r2, r3, r4, r5, lr}
ldr r1, root_pointer
ldr r1, [r1]
cmp r1, #0
beq unavailable
ldr r1, [r1, #0x1C]
cmp r1, #0
beq unavailable
mov r4, r1
ldr r1, [r1]
cmp r1, #0
beq unavailable
add r2, r1, #0x13000
ldrb r3, [r2, #0x586]
tst r3, #1
movne r0, #100
bne resolved
add r3, r1, #0x3000
ldr r3, [r3, #0x424]
cmp r3, #255
bhi unavailable
mov r0, #0
count_badges:
tst r3, #1
addne r0, r0, #1
lsrs r3, r3, #1
bne count_badges
cmp r0, #8
bne table_cap
// All badges: retain Champion cap in the native Hall of Fame transition room.
add r3, r4, #0x100
ldrh r3, [r3, #0x24]
sub r3, r3, #0x100
cmp r3, #1
moveq r0, #9
beq table_cap
// Elite Four marks are only used inside the current League attempt.
ldrb r3, [r2, #0x46A]
tst r3, #0x80
beq table_cap
ldrb r3, [r2, #0x46B]
and r3, r3, #7
cmp r3, #7
moveq r0, #9
table_cap:
adr r1, cap_table
ldrb r0, [r1, r0]
resolved:
pop {r1, r2, r3, r4, r5, pc}
unavailable:
mov r0, #100
pop {r1, r2, r3, r4, r5, pc}
root_pointer:
.word 0x005E9E90
cap_table:
.byte 100,100,100,100,100,100,100,100,100,100,0,0
