#import <UIKit/UIKit.h>
#import <Photos/Photos.h>
#import <CommonCrypto/CommonDigest.h>
#include <arpa/inet.h>
#include <unistd.h>
#include <fcntl.h>
#include <errno.h>

static BOOL readAll(int fd, void *p, size_t n) {
    while (n) {
        ssize_t got = recv(fd,p,n,0);
        if(got<=0) return NO;
        p=(char *)p+got; n-=got;
    }
    return YES;
}

@interface Receiver : UIResponder <UIApplicationDelegate>
@property(strong,nonatomic) UIWindow *window;
@property(strong,nonatomic) UILabel *label;
@property(atomic) int listener;
@property(atomic) int retries;
@property(atomic) BOOL active;
@end

@implementation Receiver
- (void)status:(NSString *)s {
    dispatch_async(dispatch_get_main_queue(),^{ self.label.text=s; });
}
- (BOOL)application:(UIApplication *)app didFinishLaunchingWithOptions:(NSDictionary *)opts {
    self.listener=-1;
    self.window=[[UIWindow alloc] initWithFrame:UIScreen.mainScreen.bounds];
    UIViewController *vc=[UIViewController new];
    self.window.rootViewController=vc;
    vc.view.backgroundColor=[UIColor colorWithRed:0.06 green:0.10 blue:0.16 alpha:1];
    self.label=[[UILabel alloc] initWithFrame:CGRectInset(vc.view.bounds,22,44)];
    self.label.autoresizingMask=UIViewAutoresizingFlexibleWidth|UIViewAutoresizingFlexibleHeight;
    self.label.font=[UIFont systemFontOfSize:22 weight:UIFontWeightMedium];
    self.label.textColor=UIColor.whiteColor;
    self.label.numberOfLines=0; self.label.textAlignment=NSTextAlignmentCenter;
    self.label.text=@"iBridge USB\n\nPovoľ pridávanie do Fotiek.";
    [vc.view addSubview:self.label];
    [self.window makeKeyAndVisible];
    return YES;
}
- (void)applicationDidBecomeActive:(UIApplication *)app {
    self.active=YES;
    [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelAddOnly handler:^(PHAuthorizationStatus st){
        dispatch_async(dispatch_get_main_queue(),^{
            if(!self.active || self.listener>=0)return;
            if(st!=PHAuthorizationStatusAuthorized && st!=PHAuthorizationStatusLimited){
                [self status:@"Povoľ pridávanie do Fotiek v Nastaveniach."]; return;
            }
            int fd=socket(AF_INET,SOCK_STREAM,0);
            struct sockaddr_in addr={0};
            addr.sin_len=sizeof(addr); addr.sin_family=AF_INET;
            addr.sin_port=htons(49171); addr.sin_addr.s_addr=htonl(INADDR_LOOPBACK);
            int on=1;
            setsockopt(fd,SOL_SOCKET,SO_REUSEADDR,&on,sizeof(on));
            if(fd<0 || bind(fd,(struct sockaddr *)&addr,sizeof(addr)) || listen(fd,3)){
                int error=errno;
                if(fd>=0)close(fd);
                if(error==EADDRINUSE && self.retries++<5){
                    dispatch_after(dispatch_time(DISPATCH_TIME_NOW,300*NSEC_PER_MSEC),dispatch_get_main_queue(),^{
                        if(self.active && self.listener<0)[self applicationDidBecomeActive:app];
                    });
                }else [self status:@"USB port nie je dostupný."];
                return;
            }
            fcntl(fd,F_SETFL,fcntl(fd,F_GETFL,0)|O_NONBLOCK);
            self.retries=0;self.listener=fd;
            app.idleTimerDisabled=YES;
            [self status:@"iBridge USB\n\nPripravené na import do Fotiek.\nNechaj toto okno otvorené."];
            dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED,0),^{
                while(self.listener==fd && self.active){
                    int client=accept(fd,NULL,NULL);
                    if(client<0){
                        if(errno==EAGAIN||errno==EWOULDBLOCK||errno==EINTR){usleep(60000);continue;}
                        break;
                    }
                    fcntl(client,F_SETFL,fcntl(client,F_GETFL,0)&~O_NONBLOCK);
                    @autoreleasepool {
                        int yes=1;
                        setsockopt(client,SOL_SOCKET,SO_NOSIGPIPE,&yes,sizeof(yes));
                        struct timeval timeout={30,0};
                        setsockopt(client,SOL_SOCKET,SO_RCVTIMEO,&timeout,sizeof(timeout));
                        unsigned char code=[self receive:client];
                        send(client,&code,1,0); close(client);
                        [self status:code==1?@"Uložené vo Fotkách ✓\n\nPripravené na ďalší súbor.":@"Import zlyhal.\nSkontroluj formát a voľné miesto."];
                    }
                }
                close(fd);
            });
        });
    }];
}
- (void)applicationDidEnterBackground:(UIApplication *)app {
    self.active=NO; app.idleTimerDisabled=NO;
    int fd=self.listener;self.listener=-1;
    if(fd>=0) shutdown(fd,SHUT_RDWR);
}
- (unsigned char)receive:(int)fd {
    unsigned char head[9];
    if(!readAll(fd,head,9)||memcmp(head,"IBP1",4))return 0;
    NSArray *extensions=@[@"jpg",@"png",@"heic",@"mp4",@"mov",@"m4v"];
    if(head[4]>=extensions.count)return 0;
    uint32_t size; memcpy(&size,head+5,4); size=ntohl(size);
    if(!size || size>2147483647)return 0;
    NSURL *url=[[NSURL fileURLWithPath:NSTemporaryDirectory()] URLByAppendingPathComponent:
        [NSUUID.UUID.UUIDString stringByAppendingPathExtension:extensions[head[4]]]];
    FILE *f=fopen(url.fileSystemRepresentation,"wb");
    if(!f)return 0;
    [self status:@"Prijímam súbor cez USB…"];
    unsigned char buf[65536],actual[32],expected[32];
    CC_SHA256_CTX hash;CC_SHA256_Init(&hash);
    while(size && self.active){
        size_t n=MIN(size,sizeof(buf));
        if(!readAll(fd,buf,n)||fwrite(buf,1,n,f)!=n)break;
        CC_SHA256_Update(&hash,buf,(CC_LONG)n);size-=n;
    }
    int error=fclose(f); CC_SHA256_Final(actual,&hash);
    BOOL ok=NO;
    if(!error && !size && readAll(fd,expected,32) && !memcmp(actual,expected,32) && self.active){
        [self status:@"Ukladám do Fotiek…"];
        BOOL movie=head[4]>=3;
        ok=[PHPhotoLibrary.sharedPhotoLibrary performChangesAndWait:^{
            PHAssetCreationRequest *req=[PHAssetCreationRequest creationRequestForAsset];
            [req addResourceWithType:(movie?PHAssetResourceTypeVideo:PHAssetResourceTypePhoto) fileURL:url options:nil];
        } error:NULL];
    }
    [NSFileManager.defaultManager removeItemAtURL:url error:nil];
    return ok?1:0;
}
@end
int main(int argc,char **argv){
    @autoreleasepool {return UIApplicationMain(argc,argv,nil,NSStringFromClass(Receiver.class));}
}
