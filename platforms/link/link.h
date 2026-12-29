#pragma once
void STStart(void);
void STStop(void);
int STConnect(const char *ip,const char *pin);
void STAllow(void);
void STFrame(int kind,int a,int b);
char *STNext(void); // caller frees each non-null message
